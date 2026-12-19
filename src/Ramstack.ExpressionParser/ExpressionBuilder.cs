using System.Linq.Expressions;
using System.Reflection;

using Ramstack.Parsing.Internal;

namespace Ramstack.Parsing;

/// <summary>
/// Represents a visitor that builds an <see cref="Expression" /> from an <see cref="Expr" /> tree.
/// </summary>
/// <param name="binder">The binder that resolves the types, members, and methods referenced in the expression.</param>
public partial class ExpressionBuilder(Binder binder) : ExprVisitor<Expression>
{
    /// <summary>
    /// The overloads of the <c>string.Concat</c> method that the <c>+</c> operator with a string operand is bound to.
    /// </summary>
    private static readonly MethodInfo[] s_concatMethods = typeof(string)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(m =>
            m.Name == nameof(string.Concat)
            && (m.CallingConvention & CallingConventions.VarArgs) == 0)
        .ToArray();

    /// <summary>
    /// The method that implements the <c>==</c> operator of delegate types.
    /// </summary>
    private static readonly MethodInfo s_delegateEquality = typeof(Delegate)
        .GetMethod("op_Equality", [typeof(Delegate), typeof(Delegate)])!;

    /// <summary>
    /// The method that implements the <c>!=</c> operator of delegate types.
    /// </summary>
    private static readonly MethodInfo s_delegateInequality = typeof(Delegate)
        .GetMethod("op_Inequality", [typeof(Delegate), typeof(Delegate)])!;

    /// <summary>
    /// The method that implements the <c>+</c> operator of delegate types.
    /// </summary>
    private static readonly MethodInfo s_delegateCombine = typeof(Delegate)
        .GetMethod(nameof(Delegate.Combine), [typeof(Delegate), typeof(Delegate)])!;

    /// <summary>
    /// The method that implements the <c>-</c> operator of delegate types.
    /// </summary>
    private static readonly MethodInfo s_delegateRemove = typeof(Delegate)
        .GetMethod(nameof(Delegate.Remove), [typeof(Delegate), typeof(Delegate)])!;

    /// <summary>
    /// Gets the binder that resolves the types, members, and methods referenced in the expression.
    /// </summary>
    public Binder Binder { get; } = binder;

    /// <inheritdoc />
    /// <remarks>
    /// Errors in the expression, such as a name that cannot be resolved or an operator that cannot be applied
    /// to its operands, are reported by throwing a <see cref="ParseErrorException" />. The exception is also thrown
    /// if the thread's stack is too small to visit the expression safely.
    /// </remarks>
    public override Expression Visit(Expr expr)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            Error.Throw("The expression is nested too deeply.");

        return base.Visit(expr);
    }

    /// <inheritdoc />
    protected internal override Expression VisitReference(Expr.Reference expr)
    {
        var symbol = ResolveSymbol(expr);
        if (symbol is Expression expression)
            return expression;

        Error.Throw($"'{expr}' is a type, which is not valid in the given context.");
        return null;
    }

    /// <inheritdoc />
    protected internal override Expression VisitLiteral(Expr.Literal expr) =>
        Expression.Constant(expr.Value);

    /// <inheritdoc />
    protected internal override Expression VisitBinary(Expr.Binary expr)
    {
        var lhs = Visit(expr.Left);
        var rhs = Visit(expr.Right);

        // The null-coalescing operator has its own rules for the null literal.
        if (expr.Operator.Name == "??")
            return ApplyNullCoalescing(expr, lhs, rhs);

        var lhsType = lhs.Type;
        var rhsType = rhs.Type;

        var method = ApplyNullLiteralConversion(expr, ref lhs, ref rhs);
        ApplyEnumZeroConversion(expr, ref lhs, ref rhs);

        switch (expr.Operator.Name)
        {
            case "&&" or "||":
                lhs = ApplyBooleanConversion(lhs);
                rhs = ApplyBooleanConversion(rhs);
                break;

            // As in C#, string concatenation is a predefined operator, so it is selected only if the type
            // of the other operand provides no applicable user-defined operator.
            case "+" when lhsType == typeof(string) || rhsType == typeof(string):
                return ApplyUserDefinedStringAddition(expr.Operator, lhs, rhs) is { } addition
                    ? addition
                    : ApplyStringConcatenation(lhs, rhs);
        }

        // The factory is resolved outside the try block, so that an unknown operator fails with NotSupportedException
        // rather than being reported as an operator that cannot be applied to its operands.
        var factory = ResolveBinaryOperatorFactory(expr.Operator.Name);

        try
        {
            // The user-defined operator selected for the null literal is applied as is. Expression would select
            // an operator by the types of the converted operands and could find one declared in the type
            // of the literal, which C# does not consider, since the literal has no type.
            var result = method is null
                ? ApplyBinaryExpression(expr.Operator, factory, lhs, rhs)
                : ApplyUserDefinedOperator(expr.Operator, method, lhs, rhs);

            if (result is BinaryExpression binary && !AreOperandsAssignable(binary))
                Error.NonApplicableBinaryOperator(expr.Operator, lhsType, rhsType);

            return result;
        }
        catch (Exception e) when (e is not ParseErrorException)
        {
            Error.NonApplicableBinaryOperator(expr.Operator, lhsType, rhsType);
        }

        return null;
    }

    /// <inheritdoc />
    protected internal override Expression VisitIndex(Expr.Indexer expr)
    {
        // As in C#, the null literal has no type, so it cannot be indexed.
        if (IsNullLiteral(expr.Expression))
            Error.NonIndexingType(null);

        var self = Visit(expr.Expression);
        var arguments = Visit(expr.Parameters).ToArray();
        var argumentTypes = GetArgumentTypes(arguments);

        try
        {
            return self.Type.IsArray ? ProcessArray() : ProcessIndex();
        }
        catch (Exception e) when (e is not ParseErrorException)
        {
            Error.Throw(e.Message);
        }

        return null;

        Expression ProcessArray()
        {
            //
            // 12.8.12.2 Array access
            // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#128122-array-access
            //
            // For each index expression in the argument_list in order, from left to right:
            // * The index expression is evaluated, let the type of the resultant value be T;
            // * This value is then converted to the first of the types: int, uint, long, ulong, or for single rank
            //   array access only, Index or Range; for which an implicit conversion (§10.2) from T exists.
            //

            // An expression tree accepts only an index of type int, so an index of another type is converted to int
            // with an overflow check, as in C#. C# does not allow Index and Range in an expression tree either.
            for (var i = 0; i < arguments.Length; i++)
            {
                var argument = arguments[i];
                var index = ApplyImplicitConversion(argument, typeof(int));

                if (index is null)
                {
                    var converted = ApplyImplicitConversion(argument, typeof(uint))
                        ?? ApplyImplicitConversion(argument, typeof(long))
                        ?? ApplyImplicitConversion(argument, typeof(ulong));

                    if (converted is null)
                        Error.MissingImplicitConversion(argument.Type, typeof(int));

                    index = Expression.ConvertChecked(converted, typeof(int));
                }

                arguments[i] = index;
            }

            return Expression.ArrayAccess(self, arguments);
        }

        Expression ProcessIndex()
        {
            var indexers = new List<PropertyInfo>();
            var methods = new List<MethodBase>();

            foreach (var pi in self.Type.GetMemberLookupTypes().SelectMany(t => t.GetProperties()))
            {
                var mi = pi.GetMethod;
                if (mi?.GetParameters().Length > 0)
                {
                    indexers.Add(pi);
                    methods.Add(mi);
                }
            }

            if (methods.Count == 0)
                Error.NonIndexingType(self.Type);

            var method = (MethodInfo?)MethodResolver.ResolveMethod(methods, argumentTypes, out var ambiguousMethods);
            if (ambiguousMethods.Length > 0)
                Error.AmbiguousMatch(ambiguousMethods.Select(m => indexers[methods.IndexOf(m)]));

            if (method is null)
                Error.CannotResolveIndexer(self.Type, GetDisplayTypes(expr.Parameters, argumentTypes));

            // As in C#, an indexer whose get accessor is not public takes part in overload resolution,
            // but cannot be read.
            if (!method.IsPublic)
                Error.InaccessibleGetAccessor(indexers[methods.IndexOf(method)]);

            var injectingArguments = CreateInjectingArguments(method, arguments);
            return Expression.Call(self, method, injectingArguments);
        }
    }

    /// <inheritdoc />
    protected internal override Expression VisitCall(Expr.Call expr)
    {
        var arguments = Visit(expr.Parameters);
        var argumentTypes = GetArgumentTypes(arguments);

        switch (expr.Expression)
        {
            case Expr.MemberAccess memberAccess:
                return ProcessMemberAccess(memberAccess);

            case Expr.Reference reference:
                return ProcessReference(reference);

            default:
                // As in C#, any expression of a delegate type can be invoked, such as the result of a method
                // or an array element.
                var target = Visit(expr.Expression);
                if (!IsDelegateType(target.Type))
                    Error.MethodNameExpected(expr.Expression);

                return InvokeDelegate(target);
        }

        Expression Invoke(Expression? instance, MethodInfo method)
        {
            var injectingArguments = CreateInjectingArguments(method, arguments);
            return Expression.Call(instance, method, injectingArguments);
        }

        Expression InvokeDelegate(Expression instance)
        {
            Debug.Assert(IsDelegateType(instance.Type));

            const BindingFlags bindingFlags = BindingFlags.Instance | BindingFlags.Public;
            var method = instance.Type.GetMethod(nameof(Action.Invoke), bindingFlags)!;

            // The binder selects a method among the overloads by the argument types, but a delegate has
            // a single Invoke method, so its arguments are checked and converted here.
            var delegateArguments = CreateDelegateArguments(method, expr.Parameters, arguments);
            if (delegateArguments is null)
                Error.InvalidDelegateArguments(instance.Type);

            return Expression.Call(instance, method, delegateArguments);
        }

        Expression ProcessMemberAccess(Expr.MemberAccess e)
        {
            var (type, instance) = ResolveMemberOwner(e.Expression);
            if (e.Member is not Expr.Reference member)
            {
                Error.MethodNameExpected(e.Member);
                return null;
            }

            var memberInfo = Binder.BindToMember(type, member.Value, isStatic: instance is null);
            if (memberInfo is not null)
            {
                if (!IsDelegateType(memberInfo.GetMemberType()))
                    Error.NonInvocableMember(member);

                // A member accessed through a type is static, so it is accessed without an instance.
                return InvokeDelegate(CreateMemberAccess(instance, memberInfo));
            }

            var methodInfo = Binder.BindToMethod(type, member.Value, argumentTypes, isStatic: instance is null);
            if (methodInfo is null)
                Error.CannotResolveMethod(member.Value, GetDisplayTypes(expr.Parameters, argumentTypes));

            return Invoke(instance, methodInfo);
        }

        Expression ProcessReference(Expr.Reference e)
        {
            switch (TryResolveSymbol(e))
            {
                case Expression expression when IsDelegateType(expression.Type):
                    return InvokeDelegate(expression);

                case Expression or Type:
                    Error.NonInvocableMember(e);
                    break;
            }

            var methodInfo = Binder.BindToMethod(null, e.Value, argumentTypes, isStatic: true);
            if (methodInfo is null)
                Error.CannotResolveMethod(e.Value, GetDisplayTypes(expr.Parameters, argumentTypes));

            var instance = methodInfo.IsStatic ? null : Binder.Context;
            return Invoke(instance, methodInfo);
        }

        // Every delegate type derives from MulticastDelegate, but Delegate and MulticastDelegate themselves
        // have no Invoke method and cannot be invoked.
        static bool IsDelegateType(Type type) =>
            type.IsSubclassOf(typeof(MulticastDelegate));
    }

    /// <inheritdoc />
    protected internal override Expression VisitMemberAccess(Expr.MemberAccess expr)
    {
        var (type, instance) = ResolveMemberOwner(expr.Expression);
        if (expr.Member is not Expr.Reference member)
        {
            Error.IdentifierExpected(expr.Member);
            return null;
        }

        var memberInfo = Binder.BindToMember(type, member.Value, isStatic: instance is null);
        if (memberInfo is null)
            Error.CannotResolveSymbol(member.Value);

        if (instance?.Type.IsSZArray == true
            && memberInfo.DeclaringType == typeof(Array)
            && memberInfo.Name == nameof(Array.Length))
            return Expression.ArrayLength(instance);

        return CreateMemberAccess(instance, memberInfo);
    }

    /// <inheritdoc />
    protected internal override Expression VisitUnary(Expr.Unary expr)
    {
        var operand = Visit(expr.Operand);

        // For an operand of a nullable value type, the operators below are lifted:
        // they apply to the underlying type and return the nullable form of their result type.
        var operandType = operand.Type;
        var nonNullableType = operandType.GetNonNullableType();
        var lifted = operandType.IsNullable();

        // C# does not define the unary '-' and '+' operators for an enum, and '~' applies to its underlying type.
        // A conversion takes the enum itself, so that converting it to object boxes the enum
        // rather than its underlying value.
        if (nonNullableType.IsEnum && expr.UnaryType != UnaryType.Convert)
        {
            if (expr.UnaryType is UnaryType.Negate or UnaryType.UnaryPlus)
                Error.NonApplicableUnaryOperator(expr, operandType);

            operand = ConvertOperand(operand, nonNullableType.GetEnumUnderlyingType(), lifted);
        }

        switch (expr.UnaryType)
        {
            // As in C#, the literals 2147483648 and 9223372036854775808 directly after a unary minus are the constants
            // int.MinValue and long.MinValue. Parentheses or the U suffix keep their uint and ulong types.
            // Other suffixes need no check: 2147483648 with L or UL is not a uint, and C# allows L for 9223372036854775808.
            case UnaryType.Negate when expr.Operand is Expr.Literal { Value: 0x80000000u, HasUnsignedSuffix: false }:
                return Expression.Constant(int.MinValue);

            case UnaryType.Negate when expr.Operand is Expr.Literal { Value: 0x8000000000000000ul, HasUnsignedSuffix: false }:
                return Expression.Constant(long.MinValue);

            // C# has no negation operator for uint, so the operand is converted to long
            // and then negated, which keeps the sign of the result.
            case UnaryType.Negate when operand.Type.GetNonNullableType() == typeof(uint):
                operand = ConvertOperand(operand, typeof(long), lifted);
                break;

            case not UnaryType.Convert:
                operand = ApplyUnaryNumericPromotion(operand);
                break;
        }

        try
        {
            // Expression does not find a user-defined operator or conversion with an 'in' parameter,
            // so such an operator is passed explicitly. Otherwise, Expression selects the operator by itself.
            switch (expr.UnaryType)
            {
                case UnaryType.Not:
                    // Expression.Not performs a bitwise complement on integers and falls back to op_OnesComplement
                    // when a type does not define op_LogicalNot, so '!' would silently work as '~'.
                    // Allow only the logical negation, as C# does. For a nullable operand,
                    // Expression.Not lifts the negation of the underlying type.
                    if (nonNullableType == typeof(bool))
                        return Expression.Not(operand);

                    var logicalNot = nonNullableType.GetMethod(
                        "op_LogicalNot",
                        BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                        [nonNullableType]) ?? TypeUtils.FindInParameterOperator("op_LogicalNot", [operand.Type]);

                    if (logicalNot is null)
                        Error.NonApplicableUnaryOperator(expr, operandType);

                    return Expression.Not(operand, logicalNot);

                case UnaryType.Negate:
                    return Expression.Negate(operand, TypeUtils.FindInParameterOperator("op_UnaryNegation", [operand.Type]));

                case UnaryType.UnaryPlus:
                    return Expression.UnaryPlus(operand, TypeUtils.FindInParameterOperator("op_UnaryPlus", [operand.Type]));

                case UnaryType.OnesComplement:
                    var onesComplement = TypeUtils.FindInParameterOperator("op_OnesComplement", [operand.Type]);
                    operand = Expression.OnesComplement(operand, onesComplement);

                    return nonNullableType.IsEnum
                        ? Expression.Convert(operand, operandType)
                        : operand;

                case UnaryType.Convert:
                    var type = Binder.BindToType(expr.Operator);
                    if (type is null)
                        Error.CannotResolveSymbol(expr.Operator);

                    if (operand.Type == type
                        || operand.Type.IsClass && type.IsAssignableFrom(operand.Type))
                        return operand;

                    return Expression.Convert(operand, type, TypeUtils.FindInParameterConversionOperator(operand.Type, type));

                default:
                    var message = $"The unary expression type '{expr.UnaryType}' is not supported.";
                    throw new ArgumentOutOfRangeException(nameof(expr), message);
            }
        }
        catch (Exception e) when (e is not ParseErrorException)
        {
            Error.NonApplicableUnaryOperator(expr, operand.Type);
        }

        return null;
    }

    /// <inheritdoc />
    protected internal override Expression VisitConditional(Expr.Conditional expr)
    {
        var test = Visit(expr.Test);
        var ifTrue = Visit(expr.IfTrue);
        var ifFalse = Visit(expr.IfFalse);

        try
        {
            var condition = ApplyBooleanConversion(test);
            var type = ApplyConditionalConversions(expr, ref ifTrue, ref ifFalse);
            return Expression.Condition(condition, ifTrue, ifFalse, type);
        }
        catch (Exception e) when (e is not ParseErrorException)
        {
            Error.Throw(e.Message);
        }

        return null;
    }

    /// <inheritdoc />
    protected internal override Expression VisitParenthesized(Expr.Parenthesized expr) =>
        Visit(expr.Expression);
}
