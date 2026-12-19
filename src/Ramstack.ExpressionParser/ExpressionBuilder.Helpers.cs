using System.Linq.Expressions;
using System.Reflection;

using Ramstack.Parsing.Internal;

namespace Ramstack.Parsing;

partial class ExpressionBuilder
{
    private object ResolveSymbol(Expr.Reference expr)
    {
        var symbol = TryResolveSymbol(expr);
        if (symbol is null)
            Error.CannotResolveSymbol(expr.Value);

        return symbol;
    }

    private object? TryResolveSymbol(Expr.Reference expr)
    {
        var name = expr.Value;
        var type = Binder.BindToType(name);

        if (type is not null)
            return type;

        var member = Binder.BindToMember(type: null, memberName: name, isStatic: true);
        if (member is null)
            return null;

        var context = member.IsStatic() ? null : Binder.Context;
        Debug.Assert(context is not null || member.IsStatic());

        return CreateMemberAccess(context, member);
    }

    /// <summary>
    /// Resolves the expression whose member is accessed, which is either a type name or a value.
    /// </summary>
    /// <param name="expr">The expression to the left of the member access.</param>
    /// <returns>
    /// The type whose member is accessed and the value whose member is accessed,
    /// or <see langword="null" /> as the value if <paramref name="expr" /> is a type name.
    /// </returns>
    private (Type Type, Expression? Instance) ResolveMemberOwner(Expr expr)
    {
        // As in C#, the null literal has no type, so it has no members.
        if (IsNullLiteral(expr))
            Error.NullLiteralMemberAccess();

        var symbol = expr is Expr.Reference reference
            ? ResolveSymbol(reference)
            : Visit(expr);

        if (symbol is Type type)
            return (type, null);

        var instance = (Expression)symbol;
        return (instance.Type, instance);
    }

    /// <summary>
    /// Creates an expression that reads the specified field or property.
    /// </summary>
    /// <param name="expression">The expression of the instance, or <see langword="null" /> for a static member.</param>
    /// <param name="member">The field or property to read.</param>
    /// <returns>
    /// The <see cref="MemberExpression" /> that reads the member.
    /// </returns>
    private static MemberExpression CreateMemberAccess(Expression? expression, MemberInfo member)
    {
        // As in C#, a property is read through its get accessor, so a property whose get accessor
        // is missing or not public cannot be read, even if its set accessor is public.
        if (member is PropertyInfo property)
        {
            var getter = property.GetMethod;
            if (getter is null)
                Error.MissingGetAccessor(property);

            if (!getter.IsPublic)
                Error.InaccessibleGetAccessor(property);
        }

        return Expression.MakeMemberAccess(expression, member);
    }

    private static Expression? ApplyImplicitConversion(Expression expression, Type conversionType)
    {
        // An implicit reference conversion, including one from an interface type to object or to a base interface,
        // leaves the expression as is.
        if (expression.Type == conversionType
            || !expression.Type.IsValueType && TypeUtils.CanAssign(expression.Type, conversionType))
            return expression;

        // A boxing conversion, for example of a number to object.
        if (expression.Type.IsValueType
            && !conversionType.IsValueType
            && TypeUtils.CanAssign(expression.Type, conversionType))
            return Expression.Convert(expression, conversionType);

        if (TypeUtils.CanConvertPrimitive(expression.Type, conversionType))
            return Expression.Convert(expression, conversionType);

        //
        // 10.2.6 Implicit nullable conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1026-implicit-nullable-conversions
        //
        // For each predefined implicit identity or numeric conversion from a non-nullable value type S
        // to a non-nullable value type T, implicit conversions exist from S? to T? and from S to T?.
        //
        if (Nullable.GetUnderlyingType(conversionType) is { } underlyingType)
        {
            var sourceType = expression.Type.GetNonNullableType();
            if (sourceType == underlyingType || TypeUtils.CanConvertPrimitive(sourceType, underlyingType))
                return Expression.Convert(expression, conversionType);
        }

        var conversion = TypeUtils.FindConversionOperator(expression.Type, conversionType);
        if (conversion is not null)
            return Expression.Convert(expression, conversionType, conversion);

        return null;
    }

    /// <summary>
    /// Applies an implicit conversion of the specified expression to <see cref="bool" />, as required for
    /// the operands of <c>&amp;&amp;</c> and <c>||</c> and the condition of <c>?:</c>.
    /// </summary>
    /// <param name="expression">The expression to convert.</param>
    /// <returns>
    /// The converted expression.
    /// </returns>
    private static Expression ApplyBooleanConversion(Expression expression)
    {
        var converted = ApplyImplicitConversion(expression, typeof(bool));
        if (converted is null)
            Error.MissingImplicitConversion(expression.Type, typeof(bool));

        return converted;
    }

    /// <summary>
    /// Converts the branches of a conditional expression to their common type.
    /// </summary>
    /// <param name="expr">The conditional expression.</param>
    /// <param name="ifTrue">The expression of the true branch.</param>
    /// <param name="ifFalse">The expression of the false branch.</param>
    /// <returns>
    /// The common type of the branches.
    /// </returns>
    /// <remarks>
    /// As in C#, the common type is the type of one of the branches, so it is <see cref="object" /> only
    /// when a branch is of that type, for example after an explicit conversion. The null literal takes the type
    /// of the other branch if that type accepts <see langword="null" />. A branch of type <see langword="void" />
    /// is rejected.
    /// </remarks>
    private static Type ApplyConditionalConversions(Expr.Conditional expr, ref Expression ifTrue, ref Expression ifFalse)
    {
        var isTrueNull = IsNullLiteral(expr.IfTrue);
        var isFalseNull = IsNullLiteral(expr.IfFalse);

        if (isTrueNull || isFalseNull)
        {
            if (!isFalseNull && CanBeNull(ifFalse.Type))
            {
                ifTrue = Expression.Constant(null, ifFalse.Type);
                return ifFalse.Type;
            }

            if (!isTrueNull && CanBeNull(ifTrue.Type))
            {
                ifFalse = Expression.Constant(null, ifTrue.Type);
                return ifTrue.Type;
            }

            Error.NonApplicableConditionalOperator(
                isTrueNull ? null : ifTrue.Type,
                isFalseNull ? null : ifFalse.Type);
        }

        // A branch of type void has no value, so the conditional expression would have none either.
        if (ifTrue.Type == typeof(void) || ifFalse.Type == typeof(void))
            Error.NonApplicableConditionalOperator(ifTrue.Type, ifFalse.Type);

        if (ifTrue.Type == ifFalse.Type)
            return ifTrue.Type;

        var trueToFalse = ApplyImplicitConversion(ifTrue, ifFalse.Type);
        var falseToTrue = ApplyImplicitConversion(ifFalse, ifTrue.Type);

        if (trueToFalse is not null && falseToTrue is null)
        {
            ifTrue = trueToFalse;
            return ifFalse.Type;
        }

        if (falseToTrue is not null && trueToFalse is null)
        {
            ifFalse = falseToTrue;
            return ifTrue.Type;
        }

        Error.NonApplicableConditionalOperator(ifTrue.Type, ifFalse.Type);
        return null;

        static bool CanBeNull(Type type) =>
            !type.IsValueType || type.IsNullable();
    }

    /// <summary>
    /// Creates a null-coalescing expression of the type that C# selects for it.
    /// </summary>
    /// <param name="expr">The null-coalescing expression.</param>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    /// <returns>
    /// The null-coalescing expression.
    /// </returns>
    private static BinaryExpression ApplyNullCoalescing(Expr.Binary expr, Expression lhs, Expression rhs)
    {
        //
        // 12.18 The null coalescing operator
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#1218-the-null-coalescing-operator
        //
        // The type of the expression a ?? b depends on which implicit conversions are available on the operands.
        // In order of preference, the type of a ?? b is A₀, A, or B, where A is the type of a (provided that a has
        // a type), B is the type of b (provided that b has a type), and A₀ is the underlying type of A if A is
        // a nullable value type, or A otherwise. Specifically, a ?? b is processed as follows:
        //
        // * If A exists and is a non-nullable value type or a pointer type in unsafe code, a compile-time error
        //   occurs.
        // * Otherwise, if A exists and is a nullable value type and an implicit conversion exists from b to A₀,
        //   the result type is A₀. At run-time, a is first evaluated. If a is not null, a is unwrapped to type A₀,
        //   and this becomes the result. Otherwise, b is evaluated and converted to type A₀, and this becomes
        //   the result.
        // * Otherwise, if A exists and an implicit conversion exists from b to A, the result type is A. At run-time,
        //   a is first evaluated. If a is not null, a becomes the result. Otherwise, b is evaluated and converted
        //   to type A, and this becomes the result.
        // * Otherwise, if A exists and is a nullable value type, b has a type B and an implicit conversion exists
        //   from A₀ to B, the result type is B. At run-time, a is first evaluated. If a is not null, a is unwrapped
        //   to type A₀ and converted to type B, and this becomes the result. Otherwise, b is evaluated and becomes
        //   the result.
        // * Otherwise, if b has a type B and an implicit conversion exists from a to B, the result type is B.
        //   At run-time, a is first evaluated. If a is not null, a is converted to type B, and this becomes
        //   the result. Otherwise, b is evaluated and becomes the result.
        // * Otherwise, a and b are incompatible, and a compile-time error occurs.
        //
        var op = expr.Operator;
        var lhsType = lhs.Type;
        var rhsType = rhs.Type;

        // The null literal has no type, so the result type is the type of the other operand,
        // to which the literal converts if that type accepts null.
        var isLhsNull = IsNullLiteral(expr.Left);
        var isRhsNull = IsNullLiteral(expr.Right);

        if (isLhsNull || isRhsNull)
        {
            var type = isLhsNull ? rhsType : lhsType;
            if (isLhsNull && isRhsNull || type.IsValueType && !type.IsNullable())
                Error.NonApplicableBinaryOperator(op, lhsType, rhsType);

            return isLhsNull
                ? Expression.Coalesce(Expression.Constant(null, type), rhs)
                : Expression.Coalesce(lhs, Expression.Constant(null, type));
        }

        if (lhsType.IsValueType && !lhsType.IsNullable())
            Error.NonApplicableBinaryOperator(op, lhsType, rhsType);

        var underlyingType = Nullable.GetUnderlyingType(lhsType);
        if (underlyingType is not null)
        {
            var value = ApplyImplicitConversion(rhs, underlyingType);
            if (value is not null)
                return Expression.Coalesce(lhs, value);
        }

        var converted = ApplyImplicitConversion(rhs, lhsType);
        if (converted is not null)
            return Expression.Coalesce(lhs, converted);

        if (underlyingType is not null)
        {
            // A non-null value of a is unwrapped and converted to B. Convert a to the nullable form of B instead,
            // which keeps its null value. For a reference type B, the conversion is a boxing conversion.
            converted = rhsType.IsValueType
                ? ApplyImplicitConversion(lhs, rhsType.IsNullable() ? rhsType : rhsType.MakeNullableType())
                : TypeUtils.CanAssign(underlyingType, rhsType)
                    ? Expression.Convert(lhs, rhsType)
                    : null;

            if (converted is not null)
                return Expression.Coalesce(converted, rhs);
        }
        else
        {
            // As in C#, for a reference conversion of a to B, the operands are used as is, and Expression selects B
            // as the type of the result. A user-defined conversion is applied through a conversion lambda.
            var parameter = Expression.Parameter(lhsType);
            var conversion = ApplyImplicitConversion(parameter, rhsType);

            if (conversion == parameter)
                return Expression.Coalesce(lhs, rhs);

            if (conversion is not null)
                return Expression.Coalesce(lhs, rhs, Expression.Lambda(conversion, parameter));
        }

        Error.NonApplicableBinaryOperator(op, lhsType, rhsType);
        return null;
    }

    /// <summary>
    /// Applies the user-defined <c>+</c> operator that C# selects for a string operand and an operand of another type.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator.</param>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    /// <returns>
    /// The <see cref="BinaryExpression" /> that applies the operator, or <see langword="null" /> if the operand types
    /// provide no applicable operator.
    /// </returns>
    private static BinaryExpression? ApplyUserDefinedStringAddition(Identifier op, Expression lhs, Expression rhs)
    {
        //
        // 12.4.5 Binary operator overload resolution
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#1245-binary-operator-overload-resolution
        //
        // If the set of candidate user-defined operators is not empty, then this becomes the set of candidate operators
        // for the operation. Otherwise, the predefined binary operator «op» implementations, including their lifted
        // forms, become the set of candidate operators for the operation.
        //
        // 12.4.6 Candidate user-defined operators
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#1246-candidate-user-defined-operators
        //
        // * For all operator «op» declarations in T₀ and all lifted forms of such operators, if at least one operator
        //   is applicable (§12.6.4.2) with respect to the argument list A, then the set of candidate operators consists
        //   of all such applicable operators in T₀.
        // * Otherwise, if T₀ is object, the set of candidate operators is empty.
        // * Otherwise, the set of candidate operators provided by T₀ is the set of candidate operators provided by
        //   the direct base class of T₀, or the effective base class of T₀ if T₀ is a type parameter.
        //

        // The string type declares no operators, so only the type of the other operand and its base classes provide
        // candidates. A lifted form needs operands of value types, so an operator with a string parameter has none.
        // As for a method call, MethodResolver considers an operator of a base class only if the derived class
        // declares no applicable one.
        var type = (lhs.Type == typeof(string) ? rhs.Type : lhs.Type).GetNonNullableType();

        var operators = type
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(m => m.Name == "op_Addition")
            .ToArray();

        if (operators.Length == 0 || MethodResolver.ResolveMethod(operators, [lhs.Type, rhs.Type], out _) is not MethodInfo method)
            return null;

        var parameters = method.GetParameters();

        return ApplyUserDefinedOperator(
            op,
            method,
            ConvertArgument(lhs, parameters[0].ParameterType),
            ConvertArgument(rhs, parameters[1].ParameterType));
    }

    /// <summary>
    /// Creates a <c>string.Concat</c> call for the <c>+</c> operator when at least one of its operands is a string.
    /// </summary>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    /// <returns>
    /// The expression that calls <c>string.Concat</c>.
    /// </returns>
    /// <remarks>
    /// A <c>string.Concat</c> call among the operands, such as the one built for <c>a + b</c>, is replaced with its
    /// arguments, so <c>a + b + c</c> becomes a single call. For a call in the expanded form, these are the elements
    /// of its array; a call with a single argument of another kind, such as <c>string.Concat(array)</c>, stays one
    /// operand. If any operand is not a string, all operands are passed as <see cref="object" />.
    /// </remarks>
    private static MethodCallExpression ApplyStringConcatenation(Expression lhs, Expression rhs)
    {
        List<Expression> arguments = [.. GetConcatOperands(lhs), .. GetConcatOperands(rhs)];

        var type = arguments.TrueForAll(a => a.Type == typeof(string)) ? typeof(string) : typeof(object);
        var types = new Type[arguments.Count];
        Array.Fill(types, type);

        var method = (MethodInfo?)MethodResolver.ResolveMethod(s_concatMethods, types, out _);
        Debug.Assert(method is not null);

        return Expression.Call(method, CreateInjectingArguments(method, arguments));

        static IReadOnlyList<Expression> GetConcatOperands(Expression expression)
        {
            if (expression is MethodCallExpression call
                && call.Method.Name == nameof(string.Concat)
                && call.Method.DeclaringType == typeof(string))
            {
                if (call.Arguments.Count != 1)
                    return call.Arguments;

                if (call.Arguments[0] is NewArrayExpression { NodeType: ExpressionType.NewArrayInit } array)
                    return array.Expressions;
            }

            return [expression];
        }
    }

    /// <summary>
    /// Determines whether the specified expression is the null literal, possibly in parentheses.
    /// </summary>
    /// <param name="expr">The expression to test.</param>
    /// <returns>
    /// <see langword="true" /> if the expression is the null literal; otherwise, <see langword="false" />.
    /// </returns>
    private static bool IsNullLiteral(Expr expr) =>
        SkipParentheses(expr) is Expr.Literal { Value: null };

    /// <summary>
    /// Determines whether the specified expression is the integer literal 0, possibly in parentheses.
    /// </summary>
    /// <param name="expr">The expression to test.</param>
    /// <returns>
    /// <see langword="true" /> if the expression is the integer literal 0; otherwise, <see langword="false" />.
    /// </returns>
    private static bool IsZeroLiteral(Expr expr) =>
        SkipParentheses(expr) is Expr.Literal { Value: 0 or 0u or 0L or 0UL };

    /// <summary>
    /// Removes any number of enclosing parentheses from the specified expression.
    /// </summary>
    /// <param name="expr">The expression to unwrap.</param>
    /// <returns>
    /// The expression without enclosing parentheses, or <paramref name="expr" /> if it is not in parentheses.
    /// </returns>
    private static Expr SkipParentheses(Expr expr)
    {
        while (expr is Expr.Parenthesized parenthesized)
            expr = parenthesized.Expression;

        return expr;
    }

    /// <summary>
    /// Converts the null literal to the parameter type of the operator that C# selects for it and the other operand,
    /// usually the nullable form of a value type in the lifted form of the operator.
    /// For a user-defined operator, the other operand is converted to its parameter type as well.
    /// </summary>
    /// <param name="expr">The binary expression.</param>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    /// <returns>
    /// The user-defined operator that C# selects, or <see langword="null" /> if the operator is selected
    /// by the types of the operands.
    /// </returns>
    private static MethodInfo? ApplyNullLiteralConversion(Expr.Binary expr, ref Expression lhs, ref Expression rhs)
    {
        if (IsNullLiteral(expr.Right))
            return ApplyNullLiteralConversion(expr.Operator, ref lhs, ref rhs, isNullOnRight: true);

        if (IsNullLiteral(expr.Left))
            return ApplyNullLiteralConversion(expr.Operator, ref rhs, ref lhs, isNullOnRight: false);

        return null;
    }

    /// <summary>
    /// Converts the null literal to the parameter type of the operator that C# selects for it and the other operand,
    /// and for a user-defined operator, the other operand as well.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator.</param>
    /// <param name="operand">The expression of the other operand.</param>
    /// <param name="literal">The expression of the null literal.</param>
    /// <param name="isNullOnRight"><see langword="true" /> if the null literal is the right operand.</param>
    /// <returns>
    /// The user-defined operator that C# selects, or <see langword="null" /> if the operator is selected
    /// by the types of the operands.
    /// </returns>
    private static MethodInfo? ApplyNullLiteralConversion(Identifier op, ref Expression operand, ref Expression literal, bool isNullOnRight)
    {
        var operandType = operand.Type;

        // These operators have no lifted forms. The literal takes the type of the other operand only if that type
        // is nullable, and the conversion to bool then rejects the literal.
        if (op.Name is "&&" or "||")
        {
            if (operandType.IsNullable())
                literal = Expression.Constant(null, operandType);

            return null;
        }

        var type = operandType.GetNonNullableType();

        // The types with predefined operators: the numeric types, including decimal, which is not primitive in .NET,
        // and bool and enum types.
        if (TypeUtils.IsNumeric(type) || type == typeof(bool) || type.IsEnum)
        {
            literal = Expression.Constant(null, GetPredefinedOperatorNullLiteralType(op, type));
            return null;
        }

        // C# applies the predefined operators of a delegate type rather than the operators declared
        // in MulticastDelegate and Delegate, and the literal takes the delegate type. For an operand of type
        // MulticastDelegate, the C# compiler ignores its operators as well and compares references.
        if (typeof(MulticastDelegate).IsAssignableFrom(operandType))
        {
            if (op.Name is "==" or "!=" or "+" or "-" && operandType != typeof(MulticastDelegate))
                literal = Expression.Constant(null, operandType);

            return null;
        }

        if (SelectUserDefinedOperator(op, operandType, isNullOnRight) is not { } candidate)
        {
            // If no operator applies, C# accepts 'x == null' and 'x != null' for x of a nullable value type and checks
            // whether x has a value. The literal takes the type of x, and Expression builds that check.
            if (op.Name is "==" or "!=" && operandType.IsNullable())
            {
                literal = Expression.Constant(null, operandType);

                // Expression lifts an equality operator of the struct whose result is not bool, which C# does not
                // consider, so the operands are replaced with x.HasValue and false.
                var nodeType = op.Name == "==" ? ExpressionType.Equal : ExpressionType.NotEqual;
                if (Expression.MakeBinary(nodeType, operand, literal).Method is not null)
                {
                    operand = Expression.Property(operand, nameof(Nullable<int>.HasValue));
                    literal = Expression.Constant(false);
                }
            }

            return null;
        }

        var converted = ConvertOperand(operand, candidate.OperandType);
        if (converted is null)
        {
            // C# also applies a conversion that requires another conversion before the conversion operator,
            // such as from S to S? for an operator that converts from S?, but it is not supported.
            var (left, right) = isNullOnRight ? (operandType, typeof(object)) : (typeof(object), operandType);
            Error.NonApplicableBinaryOperator(op, left, right);
        }

        operand = converted;
        literal = ConvertNullLiteral(candidate.LiteralType);
        return candidate.Method;
    }

    /// <summary>
    /// Converts the operand to the parameter type of the user-defined operator selected for it and the null literal.
    /// </summary>
    /// <param name="operand">The expression of the operand.</param>
    /// <param name="type">The parameter type, to which the operand converts implicitly.</param>
    /// <returns>
    /// The converted operand, or <see langword="null" /> if the conversion is not supported.
    /// </returns>
    private static Expression? ConvertOperand(Expression operand, Type type)
    {
        if (operand.Type == type)
            return operand;

        // As in C#, an implicit reference conversion of a class operand is not represented in the tree.
        if (operand.Type.IsClass && type.IsAssignableFrom(operand.Type))
            return operand;

        // A value of a struct type converts to its nullable form, and it is boxed for a reference type.
        if (TypeUtils.HasStandardImplicitConversion(operand.Type, type))
            return Expression.Convert(operand, type);

        var operators = TypeUtils.FindImplicitConversionOperators(operand.Type, type);
        if (operators.Count == 0)
            return null;

        if (operators.Count > 1)
            Error.AmbiguousMatch(operators);

        // As in C#, an operator that converts S to T is followed by the conversion to T? for a parameter of type T?,
        // and for an operand of type S?, Expression applies the operator in its lifted form.
        var method = operators[0];
        if (method.ReturnType != type && method.GetParameters()[0].ParameterType.GetNonRefType() == operand.Type)
            return Expression.Convert(Expression.Convert(operand, method.ReturnType, method), type);

        return Expression.Convert(operand, type, method);
    }

    /// <summary>
    /// Returns the null literal converted to the parameter type of a user-defined operator.
    /// </summary>
    /// <param name="type">The parameter type: a reference type, a nullable value type, or a non-nullable value type
    /// with a user-defined implicit conversion from the null literal.</param>
    /// <returns>
    /// The expression of the converted null literal.
    /// </returns>
    private static Expression ConvertNullLiteral(Type type)
    {
        if (!type.IsValueType || type.IsNullable())
            return Expression.Constant(null, type);

        // As in C#, an ambiguous conversion of the null literal does not prevent the selection of the operator,
        // but the operator cannot be applied.
        var operators = TypeUtils.FindNullLiteralConversionOperators(type);
        if (operators.Count > 1)
            Error.AmbiguousMatch(operators);

        var method = operators[0];
        var source = method.GetParameters()[0].ParameterType.GetNonRefType();

        return Expression.Convert(Expression.Constant(null, source), type, method);
    }

    /// <summary>
    /// Returns the type to which the null literal is converted opposite an operand of a type with predefined operators.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator.</param>
    /// <param name="type">The non-nullable type of the other operand: a numeric type, <see cref="bool" />, or an enum type.</param>
    /// <returns>
    /// The type of the null literal.
    /// </returns>
    private static Type GetPredefinedOperatorNullLiteralType(Identifier op, Type type)
    {
        // The predefined operators have lifted forms, and the null literal converts to their nullable operand.
        // The count of a shift operator is of type int, and with the literal on the left, as in 'null << x',
        // the operator for int is selected as well.
        if (op.Name is "<<" or ">>" or ">>>")
            return typeof(int?);

        // The operators for a type T usually take two operands of type T, so the literal takes T?. A small integral
        // type or char is promoted to int, so the literal takes int?. For an enum type E, only E + U and U + E
        // are defined, so in 'x + null' the literal takes the nullable form of the underlying type U.
        if (IsPromotedToInt32(type))
            type = typeof(int);
        else if (op.Name == "+" && type.IsEnum)
            type = type.GetEnumUnderlyingType();

        return type.MakeNullableType();
    }

    /// <summary>
    /// Selects the user-defined operator that C# applies to an operand and the null literal.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator.</param>
    /// <param name="operandType">The type of the other operand.</param>
    /// <param name="isNullOnRight"><see langword="true" /> if the null literal is the right operand.</param>
    /// <returns>
    /// The selected operator, or <see langword="null" /> if neither the type of the operand nor its base classes
    /// declare an applicable operator.
    /// </returns>
    private static OperatorCandidate? SelectUserDefinedOperator(Identifier op, Type operandType, bool isNullOnRight)
    {
        //
        // 12.4.6 Candidate user-defined operators
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#1246-candidate-user-defined-operators
        //
        // * Determine the type T₀. If T is a nullable value type, T₀ is its underlying type; otherwise, T₀ is equal to T.
        // * For all operator «op» declarations in T₀ and all lifted forms of such operators, if at least one operator
        //   is applicable with respect to the argument list A, then the set of candidate operators consists of all
        //   such applicable operators in T₀.
        // * Otherwise, if T₀ is object, the set of candidate operators is empty.
        // * Otherwise, the set of candidate operators provided by T₀ is the set of candidate operators provided by
        //   the direct base class of T₀, or the effective base class of T₀ if T₀ is a type parameter.
        //
        // 12.4.8 Lifted operators
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#1248-lifted-operators
        //
        // For the binary operators +, -, *, /, %, &, |, ^, .., <<, >>, and >>>, a lifted form of an operator exists
        // if the operand and result types are all non-nullable value types.
        // For the equality operators == and !=, a lifted form of an operator exists if the operand types are both
        // non-nullable value types and if the result type is bool.
        // For the relational operators <, >, <=, and >=, a lifted form of an operator exists if the operand types
        // are both non-nullable value types and if the result type is bool.
        //

        // The null literal has no type, so only the type of the operand and its base classes provide candidate
        // operators. An operator applies in its normal form if the operand converts implicitly to its parameter,
        // and the null literal converts to the other parameter: a reference type, a nullable value type, or
        // a struct with a user-defined implicit conversion from such a type. It applies in its lifted form if both
        // parameters are non-nullable value types, and the operand converts to the nullable form of its parameter.
        // A ref struct cannot be the underlying type of a nullable type, so an operator with an operand or result
        // of such a type has no lifted form.
        var name = GetOperatorMethodName(op);
        if (name is null)
            return null;

        var isComparison = op.Name is "<" or ">" or "<=" or ">=" or "==" or "!=";

        var candidates = new List<OperatorCandidate>();

        // The base types of a struct, ValueType and object, declare no operators.
        for (var type = operandType.GetNonNullableType(); type is not null && candidates.Count == 0; type = type.BaseType)
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (method.Name == name)
                    AddCandidates(method);

        if (candidates.Count == 0)
            return null;

        // As in the C# compiler, the operator cannot be applied if every candidate is worse than another one,
        // and the choice is ambiguous if several candidates remain.
        var operators = SelectBestOperators(candidates, operandType);
        if (operators.Count == 0)
        {
            var (left, right) = isNullOnRight ? (operandType, typeof(object)) : (typeof(object), operandType);
            Error.NonApplicableBinaryOperator(op, left, right);
        }

        if (operators.Count > 1)
            Error.AmbiguousMatch(operators.Select(c => c.Method));

        return operators[0];

        void AddCandidates(MethodInfo method)
        {
            var parameters = method.GetParameters();
            if (parameters.Length != 2)
                return;

            // An 'in' parameter takes a value of the type it refers to.
            var operandParameterType = parameters[isNullOnRight ? 0 : 1].ParameterType.GetNonRefType();
            var literalParameterType = parameters[isNullOnRight ? 1 : 0].ParameterType.GetNonRefType();

            // Pointer parameters are not supported.
            if (operandParameterType.IsPointer || literalParameterType.IsPointer)
                return;

            var isOperandApplicable = TypeUtils.HasImplicitConversion(operandType, operandParameterType);

            if (!literalParameterType.IsValueType || literalParameterType.IsNullable())
            {
                if (isOperandApplicable)
                    candidates.Add(new(method, operandParameterType, literalParameterType, IsLifted: false));

                return;
            }

            // An expression tree cannot contain a value of a ref struct type, and C# rejects such expressions as well.
            if (literalParameterType.IsByRefLike)
                return;

            // The null literal converts to a non-nullable value type only through a user-defined implicit conversion.
            if (isOperandApplicable && TypeUtils.FindNullLiteralConversionOperators(literalParameterType).Count != 0)
                candidates.Add(new(method, operandParameterType, literalParameterType, IsLifted: false));

            if (operandParameterType.IsValueType && !operandParameterType.IsByRefLike && !operandParameterType.IsNullable())
            {
                var returnType = method.ReturnType;
                var hasLiftedForm = !isComparison
                    ? returnType.IsValueType && !returnType.IsByRefLike && !returnType.IsNullable()
                    : returnType == typeof(bool);

                // The C# compiler lifts the equality operators only if both operand types are the same,
                // so 'x == null' ignores operators such as BigInteger == long.
                if (hasLiftedForm && (op.Name is not ("==" or "!=") || literalParameterType == operandParameterType))
                {
                    var liftedOperandType = operandParameterType.MakeNullableType();

                    if (TypeUtils.HasImplicitConversion(operandType, liftedOperandType))
                        candidates.Add(new(method, liftedOperandType, literalParameterType.MakeNullableType(), IsLifted: true));
                }
            }
        }
    }

    /// <summary>
    /// Returns the name of the method that implements the specified binary operator in a user-defined type.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator.</param>
    /// <returns>
    /// The name of the method, or <see langword="null" /> if the operator has no user-defined implementation.
    /// </returns>
    private static string? GetOperatorMethodName(Identifier op)
    {
        // Shift operators are omitted, since only the predefined shift operators are supported.
        return op.Name switch
        {
            "+" => "op_Addition",
            "-" => "op_Subtraction",
            "*" => "op_Multiply",
            "/" => "op_Division",
            "%" => "op_Modulus",
            "&" => "op_BitwiseAnd",
            "|" => "op_BitwiseOr",
            "^" => "op_ExclusiveOr",
            "<" => "op_LessThan",
            ">" => "op_GreaterThan",
            "<=" => "op_LessThanOrEqual",
            ">=" => "op_GreaterThanOrEqual",
            "==" => "op_Equality",
            "!=" => "op_Inequality",
            _ => null
        };
    }

    /// <summary>
    /// Selects the user-defined operators applicable to an operand and the null literal
    /// that no other candidate is better than.
    /// </summary>
    /// <param name="candidates">The applicable operators.</param>
    /// <param name="operandType">The type of the operand.</param>
    /// <returns>
    /// The best operator, several operators if the choice is ambiguous, or none if every candidate
    /// is worse than another one.
    /// </returns>
    private static List<OperatorCandidate> SelectBestOperators(List<OperatorCandidate> candidates, Type operandType)
    {
        // The C# compiler discards each operator that is worse than another one and selects the remaining operator.
        // The specification instead requires the selected operator to be better than all others. The two agree unless
        // the relation is not transitive, as with user-defined implicit conversions: then an operator may remain
        // without being better than all others, or every operator may be discarded.
        var result = new List<OperatorCandidate>();

        for (var i = 0; i < candidates.Count; i++)
        {
            var isWorse = false;

            for (var j = 0; j < candidates.Count && !isWorse; j++)
                if (i != j)
                    isWorse = IsBetterOperator(candidates[j], candidates[i]);

            if (!isWorse)
                result.Add(candidates[i]);
        }

        return result;

        bool IsBetterOperator(OperatorCandidate c1, OperatorCandidate c2)
        {
            // If the parameter types are the same, as for an operator declared with nullable parameters
            // and the lifted form of another, the C# compiler prefers the operator that is not lifted.
            if (c1.OperandType == c2.OperandType && c1.LiteralType == c2.LiteralType)
                return !c1.IsLifted && c2.IsLifted;

            // As in C# (12.6.4.3 Better function member), the operator is better if the conversion of neither operand
            // to its parameter is worse, and the conversion of at least one operand is better.
            var operand = CompareConversions(operandType, c1.OperandType, c2.OperandType);
            var literal = CompareConversions(source: null, c1.LiteralType, c2.LiteralType);

            return operand >= 0 && literal >= 0 && operand + literal > 0;
        }
    }

    /// <summary>
    /// Compares the conversions of an operand to two parameter types.
    /// </summary>
    /// <param name="source">The type of the operand, or <see langword="null" /> for the null literal.</param>
    /// <param name="type1">The first parameter type.</param>
    /// <param name="type2">The second parameter type.</param>
    /// <returns>
    /// A positive number if the conversion to <paramref name="type1" /> is better, a negative number
    /// if the conversion to <paramref name="type2" /> is better, or <c>0</c> if neither is better.
    /// </returns>
    private static int CompareConversions(Type? source, Type type1, Type type2)
    {
        if (type1 == type2)
            return 0;

        // As in C# (12.6.4.5 Better conversion from expression), the conversion to the type that the operand exactly
        // matches, that is, the type of the operand, is better. Otherwise, the conversion to the better conversion
        // target is better. The null literal has no type, so it matches neither type.
        if (source == type1)
            return 1;

        if (source == type2)
            return -1;

        if (TypeUtils.IsBetterConversionTarget(type1, type2))
            return 1;

        if (TypeUtils.IsBetterConversionTarget(type2, type1))
            return -1;

        return 0;
    }

    /// <summary>
    /// Converts the integer literal 0 opposite an operand of an enum type to that enum type
    /// if the operator is defined for two operands of the enum type. As in the C# compiler, a literal
    /// of the underlying type on the right of <c>-</c> is left unchanged, so <c>x - 0</c> returns
    /// the enum type rather than the underlying type.
    /// </summary>
    /// <param name="expr">The binary expression.</param>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    private static void ApplyEnumZeroConversion(Expr.Binary expr, ref Expression lhs, ref Expression rhs)
    {
        //
        // 10.2.4 Implicit enumeration conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1024-implicit-enumeration-conversions
        //
        // An implicit enumeration conversion permits a constant expression with any integer type and the value zero
        // to be converted to any enum type and to any nullable value type whose underlying type is an enum type.
        //
        // Of such constant expressions, only the integer literal 0 is recognized.
        //
        if (expr.Operator.Name is not ("-" or "&" or "|" or "^" or "==" or "!=" or "<" or ">" or "<=" or ">="))
            return;

        var lhsType = lhs.Type.GetNonNullableType();
        var rhsType = rhs.Type.GetNonNullableType();

        if (lhsType.IsEnum && IsZeroLiteral(expr.Right))
        {
            // Both E - E and E - U accept 'x - 0'. As in the C# compiler, E - U is selected and returns E
            // if the literal is of the underlying type U; otherwise, E - E is selected and returns U, as in 'x - 0L'.
            if (expr.Operator.Name != "-" || rhsType != lhsType.GetEnumUnderlyingType())
                rhs = Expression.Convert(rhs, lhsType);
        }
        else if (rhsType.IsEnum && IsZeroLiteral(expr.Left))
        {
            // As in the C# compiler, E - E is selected for '0 - x' over U - E, so the result is of the underlying type.
            lhs = Expression.Convert(lhs, rhsType);
        }
    }

    /// <summary>
    /// Returns the types of the specified arguments.
    /// </summary>
    /// <param name="arguments">The expressions of the arguments.</param>
    /// <returns>
    /// An array that contains the types of <paramref name="arguments" /> in the same order.
    /// </returns>
    private static Type[] GetArgumentTypes(IReadOnlyList<Expression> arguments)
    {
        if (arguments.Count == 0)
            return [];

        var types = new Type[arguments.Count];
        for (var i = 0; i < types.Length; i++)
            types[i] = arguments[i].Type;

        return types;
    }

    /// <summary>
    /// Returns the types of the specified arguments to show in an error message.
    /// </summary>
    /// <param name="nodes">The nodes of the arguments.</param>
    /// <param name="types">The types of the arguments.</param>
    /// <returns>
    /// The types of the arguments in the same order, with <see langword="null" /> for the null literal.
    /// </returns>
    private static IEnumerable<Type?> GetDisplayTypes(IReadOnlyList<Expr> nodes, Type[] types) =>
        types.Select((type, i) => IsNullLiteral(nodes[i]) ? null : type);

    private static List<Expression> CreateInjectingArguments(MethodInfo method, IReadOnlyList<Expression> args)
    {
        var parameters = method.GetParameters();
        var list = new List<Expression>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            var parameter = parameters[i];

            if (parameter.GetCustomAttribute<ParamArrayAttribute>() is not null)
            {
                Debug.Assert(parameter.ParameterType.IsSZArray);
                Debug.Assert(parameter.ParameterType.GetElementType() is not null);

                //
                // When the only argument for the parameter array converts to the array type,
                // the call is in its normal form, and the argument is passed as the array itself, as in C#.
                // MethodResolver selects the normal form under the same condition.
                //
                if (i != args.Count - 1 || !TypeUtils.CanAssign(arg.Type, parameter.ParameterType))
                {
                    var paramArray = new List<Expression>();
                    var paramArrayType = parameter.ParameterType.GetElementType()!;

                    for (; i < args.Count; i++)
                        paramArray.Add(ConvertArgument(args[i], paramArrayType));

                    list.Add(
                        Expression.NewArrayInit(
                            paramArrayType,
                            paramArray));

                    break;
                }
            }

            list.Add(ConvertArgument(arg, parameter.ParameterType));
        }

        // As in C#, a parameter array without arguments gets an empty array,
        // and an omitted optional parameter gets its default value.
        for (var i = list.Count; i < parameters.Length; i++)
        {
            var parameter = parameters[i];

            if (parameter.GetCustomAttribute<ParamArrayAttribute>() is not null)
            {
                list.Add(Expression.NewArrayInit(parameter.ParameterType.GetElementType()!));
            }
            else if (parameter.IsOptional)
            {
                list.Add(CreateDefaultArgument(parameter));
            }
            else
            {
                // A required parameter is left without an argument only for a method that does not
                // accept these arguments, so let Expression.Call report the argument count.
                break;
            }
        }

        return list;
    }

    /// <summary>
    /// Converts the arguments of a delegate invocation to the parameter types of the Invoke method of the delegate.
    /// </summary>
    /// <param name="method">The Invoke method of the delegate.</param>
    /// <param name="nodes">The nodes of the arguments.</param>
    /// <param name="args">The expressions of the arguments.</param>
    /// <returns>
    /// The arguments for the parameters of the method, or <see langword="null" /> if the method is not applicable
    /// to the arguments.
    /// </returns>
    private static List<Expression>? CreateDelegateArguments(MethodInfo method, IReadOnlyList<Expr> nodes, IReadOnlyList<Expression> args)
    {
        //
        // 12.6.4.2 Applicable function member
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12642-applicable-function-member
        //
        // A function member is applicable in its normal form if each argument is implicitly convertible
        // to the type of its parameter, and each parameter without an argument is optional. If a function member
        // with a parameter array is not applicable in its normal form, it can be applicable in its expanded form,
        // where the parameter array is replaced with zero or more parameters of its element type.
        //

        // A delegate has a single Invoke method, so only its applicability is checked.
        var parameters = method.GetParameters();
        var hasParamArray = parameters is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute));

        // As in MethodResolver, an argument cannot have the 'ref' or 'out' modifier.
        if (Array.Exists(parameters, static p => p.IsRefOrOut()))
            return null;

        return ConvertArguments(parameters.Length)
            ?? (hasParamArray ? ConvertArguments(parameters.Length - 1) : null);

        // Converts the arguments for the specified number of leading parameters and, if the parameter array
        // is not among them, the remaining arguments for its elements.
        List<Expression>? ConvertArguments(int count)
        {
            if (count == parameters.Length && args.Count > count)
                return null;

            var list = new List<Expression>(parameters.Length);

            for (var i = 0; i < count; i++)
            {
                var parameter = parameters[i];

                if (i < args.Count)
                {
                    if (ConvertDelegateArgument(nodes[i], args[i], parameter.ParameterType.GetNonRefType()) is not { } argument)
                        return null;

                    list.Add(argument);
                }
                else if (parameter.IsOptional)
                {
                    list.Add(CreateDefaultArgument(parameter));
                }
                else
                {
                    return null;
                }
            }

            if (count < parameters.Length)
            {
                var elementType = parameters[count].ParameterType.GetElementType()!;
                var elements = new List<Expression>();

                for (var i = count; i < args.Count; i++)
                {
                    if (ConvertDelegateArgument(nodes[i], args[i], elementType) is not { } element)
                        return null;

                    elements.Add(element);
                }

                list.Add(Expression.NewArrayInit(elementType, elements));
            }

            return list;
        }
    }

    /// <summary>
    /// Converts an argument of a delegate invocation to the type of its parameter.
    /// </summary>
    /// <param name="node">The node of the argument.</param>
    /// <param name="argument">The expression of the argument.</param>
    /// <param name="type">The type of the parameter.</param>
    /// <returns>
    /// The converted argument, or <see langword="null" /> if the argument does not convert implicitly to the type.
    /// </returns>
    private static Expression? ConvertDelegateArgument(Expr node, Expression argument, Type type)
    {
        // Pointer parameters are not supported.
        if (type.IsPointer)
            return null;

        // The null literal converts to a reference type, a nullable value type, or a struct with a user-defined
        // implicit conversion from such a type. An expression tree cannot contain a value of a ref struct type.
        if (IsNullLiteral(node))
            return !type.IsValueType || type.IsNullable()
                || !type.IsByRefLike && TypeUtils.FindNullLiteralConversionOperators(type).Count != 0
                ? ConvertNullLiteral(type)
                : null;

        return TypeUtils.HasImplicitConversion(argument.Type, type) || HasConstantConversion(argument, type)
            ? ConvertArgument(argument, type)
            : null;
    }

    /// <summary>
    /// Determines whether an integer constant converts implicitly to the specified type because of its value.
    /// </summary>
    /// <param name="argument">The expression to convert.</param>
    /// <param name="type">The type to convert to.</param>
    /// <returns>
    /// <see langword="true" /> if the expression is an integer constant whose value converts to the type;
    /// otherwise, <see langword="false" />.
    /// </returns>
    private static bool HasConstantConversion(Expression argument, Type type)
    {
        //
        // 10.2.11 Implicit constant expression conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#10211-implicit-constant-expression-conversions
        //
        // A constant expression of type int can be converted to type sbyte, byte, short, ushort, uint, or ulong,
        // provided the value of the constant expression is within the range of the destination type.
        // A constant expression of type long can be converted to type ulong, provided the value of the constant
        // expression is not negative.
        //
        // 10.2.4 Implicit enumeration conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1024-implicit-enumeration-conversions
        //
        // An implicit enumeration conversion permits a constant expression with any integer type and the value zero
        // to be converted to any enum type and to any nullable value type whose underlying type is an enum type.
        //

        // Of such constant expressions, only a literal and a negated literal are recognized. A conversion
        // to the nullable form of a type follows the conversion to the type itself.
        var value = argument switch
        {
            ConstantExpression constant => constant.Value,
            UnaryExpression { NodeType: ExpressionType.Negate, Operand: ConstantExpression { Value: int number } } => -number,
            UnaryExpression { NodeType: ExpressionType.Negate, Operand: ConstantExpression { Value: long number } } => -number,
            _ => null
        };

        type = type.GetNonNullableType();

        if (type.IsEnum)
            return value is 0 or 0u or 0L or 0UL;

        return value switch
        {
            int number => Type.GetTypeCode(type) switch
            {
                TypeCode.SByte => number is >= sbyte.MinValue and <= sbyte.MaxValue,
                TypeCode.Byte => number is >= byte.MinValue and <= byte.MaxValue,
                TypeCode.Int16 => number is >= short.MinValue and <= short.MaxValue,
                TypeCode.UInt16 => number is >= ushort.MinValue and <= ushort.MaxValue,
                TypeCode.UInt32 or TypeCode.UInt64 => number >= 0,
                _ => false
            },
            long number => type == typeof(ulong) && number >= 0,
            _ => false
        };
    }

    /// <summary>
    /// Creates the default argument for an optional parameter or a parameter array without arguments.
    /// </summary>
    /// <param name="parameter">The parameter.</param>
    /// <returns>
    /// The expression of the default value of the parameter.
    /// </returns>
    private static Expression CreateDefaultArgument(ParameterInfo parameter)
    {
        // An optional 'in' parameter gets a value of the type it refers to.
        var type = parameter.ParameterType.GetNonRefType();
        var value = parameter.DefaultValue;

        // A parameter declared with [Optional] and without a default value gets Type.Missing
        // if its type is object, and the default value of its type otherwise, as in C#.
        if (value is Missing)
            return type == typeof(object)
                ? Expression.Constant(value, type)
                : Expression.Default(type);

        // The default value of a struct, as in 'Guid guid = default', is also stored as null.
        if (value is null)
            return type.IsValueType && !type.IsNullable()
                ? Expression.Default(type)
                : Expression.Constant(null, type);

        // The default value of a nullable enum is stored as its underlying integer.
        var underlyingType = Nullable.GetUnderlyingType(type) ?? type;
        if (underlyingType.IsEnum && value.GetType() != underlyingType)
            value = Enum.ToObject(underlyingType, value);

        return Expression.Constant(value, type);
    }

    /// <summary>
    /// Converts an argument to the type of its parameter.
    /// </summary>
    /// <param name="argument">The expression of the argument.</param>
    /// <param name="type">The type of the parameter.</param>
    /// <returns>
    /// The argument itself if it is of the type or of a class assignable to it; otherwise, the conversion of the argument.
    /// </returns>
    private static Expression ConvertArgument(Expression argument, Type type)
    {
        // An argument for an 'in' or 'ref readonly' parameter is passed as a value of the type the parameter
        // refers to, and Expression passes it by reference.
        type = type.GetNonRefType();

        if (argument.Type == type)
            return argument;

        if (argument.Type.IsClass)
            if (type.IsAssignableFrom(argument.Type))
                return argument;

        // Expression does not find a user-defined conversion with an 'in' parameter, so such a conversion is passed
        // explicitly. A standard conversion needs no conversion operator, and the lookup is skipped for it.
        var method = !TypeUtils.HasStandardImplicitConversion(argument.Type, type)
            ? TypeUtils.FindInParameterConversionOperator(argument.Type, type)
            : null;

        return Expression.Convert(argument, type, method);
    }

    private static Expression ApplyBinaryExpression(Identifier op, Func<Expression, Expression, Expression> apply, Expression lhs, Expression rhs)
    {
        if (op.Name is ">>" or ">>>" or "<<")
            return ApplyShiftOperator(op, apply, lhs, rhs);

        if (op.Name is "==" or "!=" or "+" or "-" && GetDelegateOperatorType(lhs.Type, rhs.Type) is { } delegateType)
            return ApplyDelegateOperator(op, delegateType, lhs, rhs);

        //
        // 12.4.8 Lifted operators
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#1248-lifted-operators
        //
        // The operators on non-nullable value types have lifted forms, which take and return the nullable forms
        // of the types. If either operand is of a nullable value type, the operator is selected by the underlying
        // types of the operands, and both operands are converted to the nullable forms of the operator's operand types.
        //
        var lhsType = lhs.Type;
        var rhsType = rhs.Type;

        var lifted = lhsType.IsNullable() || rhsType.IsNullable();
        var lhsNonNullableType = lhsType.GetNonNullableType();
        var rhsNonNullableType = rhsType.GetNonNullableType();

        var enumType = lhsNonNullableType.IsEnum
            ? lhsNonNullableType
            : rhsNonNullableType.IsEnum
                ? rhsNonNullableType
                : null;

        // The type to which the result of an enum operator is converted. It remains null for an enum comparison,
        // whose result is bool, and if neither operand is of an enum type.
        Type? enumResultType = null;

        if (enumType is not null)
        {
            //
            // 12.10.5 Addition operator, 12.10.6 Subtraction operator, 12.12.6 Enumeration comparison operators,
            // and 12.13.3 Enumeration logical operators
            // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12105-addition-operator
            //
            // Every enum type E with the underlying type U implicitly provides the following operators:
            //
            //   E operator +(E x, U y);
            //   E operator +(U x, E y);
            //   U operator -(E x, E y);
            //   E operator -(E x, U y);
            //   E operator &(E x, E y);  and likewise |, ^
            //   bool operator ==(E x, E y);  and likewise !=, <, >, <=, >=
            //
            // Each operator is evaluated on the values converted to U, as in (E)((U)x + (U)y).
            // The C# compiler also accepts U - E and returns E, so it is supported as well.
            //
            var enumUnderlyingType = enumType.GetEnumUnderlyingType();
            var otherType = lhsNonNullableType.IsEnum ? rhsNonNullableType : lhsNonNullableType;

            var isEnumPair = lhsNonNullableType == rhsNonNullableType;
            var isUnderlyingPair = otherType == enumUnderlyingType
                || TypeUtils.CanConvertPrimitive(otherType, enumUnderlyingType);

            switch (op.Name)
            {
                case "+" when isUnderlyingPair:
                case "-" when isUnderlyingPair:
                case "&" or "|" or "^" when isEnumPair:
                    enumResultType = enumType;
                    break;

                case "-" when isEnumPair:
                    enumResultType = enumUnderlyingType;
                    break;

                case "==" or "!=" or "<" or ">" or "<=" or ">=" when isEnumPair:
                    break;

                default:
                    Error.NonApplicableBinaryOperator(op, lhsType, rhsType);
                    break;
            }

            if (lhsNonNullableType.IsEnum)
                lhs = ConvertOperand(lhs, enumUnderlyingType, lifted);

            if (rhsNonNullableType.IsEnum)
                rhs = ConvertOperand(rhs, enumUnderlyingType, lifted);
        }

        ApplyBinaryNumericPromotions(op, ref lhs, ref rhs);

        if (lifted)
        {
            // Expression lifts a user-defined operator, such as DateTime subtraction, only if both operands
            // are of nullable types, so convert the remaining operand of a non-nullable value type.
            if (lhs.Type.IsValueType)
                lhs = ConvertOperand(lhs, lhs.Type.GetNonNullableType(), lifted: true);

            if (rhs.Type.IsValueType)
                rhs = ConvertOperand(rhs, rhs.Type.GetNonNullableType(), lifted: true);
        }

        // Expression does not find a user-defined operator with 'in' parameters, so such an operator
        // is passed explicitly.
        var inOperator = GetOperatorMethodName(op) is { } name
            ? TypeUtils.FindInParameterOperator(name, [lhs.Type, rhs.Type])
            : null;

        var result = inOperator is not null
            ? ApplyUserDefinedOperator(op, inOperator, lhs, rhs)
            : apply(lhs, rhs);

        // Expression also lifts a user-defined equality or relational operator whose result type is not bool,
        // while C# lifts such an operator only if its result type is bool.
        if (op.Name is "==" or "!=" or "<" or ">" or "<=" or ">="
            && result is BinaryExpression { IsLifted: true, Method: { } method }
            && method.ReturnType != typeof(bool))
            Error.NonApplicableBinaryOperator(op, lhsType, rhsType);

        return enumResultType is not null
            ? ConvertOperand(result, enumResultType, lifted)
            : result;
    }

    /// <summary>
    /// Determines whether the operands of reference types convert to the operand types of the operator that
    /// <see cref="Expression" /> selected for them.
    /// </summary>
    /// <param name="expression">The expression that applies the operator.</param>
    /// <returns>
    /// <see langword="true" /> if the operands convert by the rules of C#; otherwise, <see langword="false" />.
    /// </returns>
    private static bool AreOperandsAssignable(BinaryExpression expression)
    {
        // Expression selects an operator by the rules of the CLR, so it passes int[] to an operator that takes uint[]
        // and compares values of these types by reference.
        var lhsType = expression.Left.Type;
        var rhsType = expression.Right.Type;

        if (expression.Method is { } method)
            return method.GetParameters() is [var left, var right]
                && IsAssignable(lhsType, left.ParameterType.GetNonRefType())
                && IsAssignable(rhsType, right.ParameterType.GetNonRefType());

        // Operands are compared by reference if one of them converts to the type of the other. An operand
        // of an interface type is compared with any other, although C# rejects some of these comparisons,
        // such as one with an array that does not implement the interface.
        return expression.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual)
            || lhsType.IsInterface
            || rhsType.IsInterface
            || IsAssignable(lhsType, rhsType)
            || IsAssignable(rhsType, lhsType);

        static bool IsAssignable(Type source, Type target) =>
            source.IsValueType || TypeUtils.CanAssign(source, target);
    }

    private static Expression ApplyShiftOperator(Identifier op, Func<Expression, Expression, Expression> apply, Expression lhs, Expression rhs)
    {
        // The predefined shift operators take an int, uint, long, or ulong value and an int count,
        // so an operand of a smaller integral type, including char, is converted to int, as in C#.
        var lhsType = lhs.Type;
        var rhsType = rhs.Type;
        var lifted = lhsType.IsNullable() || rhsType.IsNullable();

        lhs = ApplyUnaryNumericPromotion(lhs);
        rhs = ApplyUnaryNumericPromotion(rhs);

        var shiftType = lhs.Type.GetNonNullableType();
        if (!TypeUtils.IsInteger(shiftType) || rhs.Type.GetNonNullableType() != typeof(int))
            Error.NonApplicableBinaryOperator(op, lhsType, rhsType);

        if (op.Name == ">>>")
        {
            if (shiftType == typeof(int))
                return ConvertOperand(
                    apply(ConvertOperand(lhs, typeof(uint), lifted), rhs),
                    typeof(int),
                    lifted);

            if (shiftType == typeof(long))
                return ConvertOperand(
                    apply(ConvertOperand(lhs, typeof(ulong), lifted), rhs),
                    typeof(long),
                    lifted);
        }

        return apply(lhs, rhs);
    }

    /// <summary>
    /// Returns the delegate type whose predefined operators apply to operands of the specified types.
    /// </summary>
    /// <param name="lhsType">The type of the left operand.</param>
    /// <param name="rhsType">The type of the right operand.</param>
    /// <returns>
    /// The delegate type, or <see langword="null" /> if either operand is not of a delegate type or neither type
    /// converts to the other.
    /// </returns>
    private static Type? GetDelegateOperatorType(Type lhsType, Type rhsType)
    {
        // Delegate and MulticastDelegate are not delegate types. Their equality operators are user-defined,
        // and Expression selects them by the types of the operands, as C# does.
        if (!lhsType.IsSubclassOf(typeof(MulticastDelegate)) || !rhsType.IsSubclassOf(typeof(MulticastDelegate)))
            return null;

        // A delegate type converts to another delegate type only by variance, as Func<string> converts
        // to Func<object>. The C# compiler accepts such operands for the equality operators as well,
        // although 12.15.9 requires an identity conversion between their types.
        if (TypeUtils.CanAssign(rhsType, lhsType))
            return lhsType;

        if (TypeUtils.CanAssign(lhsType, rhsType))
            return rhsType;

        return null;
    }

    /// <summary>
    /// Applies the predefined operator of the specified delegate type.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator: <c>==</c>, <c>!=</c>, <c>+</c>, or <c>-</c>.</param>
    /// <param name="type">The delegate type whose operator applies.</param>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    /// <returns>
    /// The expression that applies the operator.
    /// </returns>
    private static Expression ApplyDelegateOperator(Identifier op, Type type, Expression lhs, Expression rhs)
    {
        //
        // 12.13.5 Addition operator, 12.13.6 Subtraction operator, and 12.15.9 Delegate equality operators
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12135-addition-operator
        //
        // Every delegate type implicitly provides the following predefined operators, where D is the delegate type:
        //
        //   D operator +(D x, D y);
        //   D operator -(D x, D y);
        //
        // The predefined delegate equality operators are:
        //
        //   bool operator ==(System.Delegate x, System.Delegate y);
        //   bool operator !=(System.Delegate x, System.Delegate y);
        //

        // As in C#, the operators are applied through the methods of Delegate, and the result of combination
        // and removal is converted to D.
        switch (op.Name)
        {
            case "==" or "!=":
                // C# compares a delegate with the null literal by reference, which gives the same result.
                // Only the null literal, which has the delegate type here, is an operand that is a null constant.
                var method = lhs is not ConstantExpression { Value: null } && rhs is not ConstantExpression { Value: null }
                    ? op.Name == "==" ? s_delegateEquality : s_delegateInequality
                    : null;

                var nodeType = op.Name == "==" ? ExpressionType.Equal : ExpressionType.NotEqual;
                return Expression.MakeBinary(nodeType, lhs, rhs, liftToNull: false, method);

            case "+":
                return Expression.Convert(Expression.Add(lhs, rhs, s_delegateCombine), type);

            case "-":
                return Expression.Convert(Expression.Subtract(lhs, rhs, s_delegateRemove), type);

            default:
                throw new NotSupportedException($"Operator '{op.Name}' is not supported.");
        }
    }

    /// <summary>
    /// Applies the specified user-defined operator to operands of its parameter types
    /// or, in its lifted form, of their nullable forms.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the operator.</param>
    /// <param name="method">The method that implements the operator.</param>
    /// <param name="lhs">The expression of the left operand.</param>
    /// <param name="rhs">The expression of the right operand.</param>
    /// <returns>
    /// The <see cref="BinaryExpression" /> that applies the operator.
    /// </returns>
    private static BinaryExpression ApplyUserDefinedOperator(Identifier op, MethodInfo method, Expression lhs, Expression rhs)
    {
        var nodeType = op.Name switch
        {
            "+" => ExpressionType.Add,
            "-" => ExpressionType.Subtract,
            "*" => ExpressionType.Multiply,
            "/" => ExpressionType.Divide,
            "%" => ExpressionType.Modulo,
            "&" => ExpressionType.And,
            "|" => ExpressionType.Or,
            "^" => ExpressionType.ExclusiveOr,
            "<" => ExpressionType.LessThan,
            ">" => ExpressionType.GreaterThan,
            "<=" => ExpressionType.LessThanOrEqual,
            ">=" => ExpressionType.GreaterThanOrEqual,
            "==" => ExpressionType.Equal,
            "!=" => ExpressionType.NotEqual,
            _ => throw new NotSupportedException($"Operator '{op.Name}' is not supported.")
        };

        // As in C#, the lifted forms of the equality and relational operators return bool rather than bool?.
        return Expression.MakeBinary(nodeType, lhs, rhs, liftToNull: false, method);
    }

    /// <summary>
    /// Converts an operand to the specified type, or to the nullable form of the type for a lifted operator.
    /// </summary>
    /// <param name="operand">The expression of the operand.</param>
    /// <param name="type">The non-nullable value type to convert to.</param>
    /// <param name="lifted"><see langword="true" /> to convert to the nullable form of <paramref name="type" />.</param>
    /// <returns>
    /// The converted expression, or <paramref name="operand" /> if it is already of the resulting type.
    /// </returns>
    private static Expression ConvertOperand(Expression operand, Type type, bool lifted)
    {
        if (lifted)
            type = type.MakeNullableType();

        return operand.Type != type
            ? Expression.Convert(operand, type)
            : operand;
    }

    private static Expression ApplyUnaryNumericPromotion(Expression operand)
    {
        //
        // 12.4.7.2 Unary numeric promotions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12472-unary-numeric-promotions
        //
        // Unary numeric promotion consists of converting operands of type sbyte, byte, short, ushort, or char to type int.
        // For a lifted operator, an operand of the nullable form of these types is converted to int?.
        //
        if (IsPromotedToInt32(operand.Type.GetNonNullableType()))
            return ConvertOperand(operand, typeof(int), operand.Type.IsNullable());

        return operand;
    }

    /// <summary>
    /// Determines whether unary numeric promotion converts a value of the specified type to <see cref="int" />.
    /// </summary>
    /// <param name="type">The non-nullable type to test.</param>
    /// <returns>
    /// <see langword="true" /> if <paramref name="type" /> is <see cref="sbyte" />, <see cref="byte" />,
    /// <see cref="short" />, <see cref="ushort" />, or <see cref="char" />; otherwise, <see langword="false" />.
    /// </returns>
    private static bool IsPromotedToInt32(Type type)
    {
        return type == typeof(sbyte)
            || type == typeof(byte)
            || type == typeof(short)
            || type == typeof(ushort)
            || type == typeof(char);
    }

    private static void ApplyBinaryNumericPromotions(Identifier op, ref Expression lhs, ref Expression rhs)
    {
        //
        // 12.4.7.3 Binary numeric promotions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12473-binary-numeric-promotions
        //
        // Binary numeric promotion implicitly converts both operands to a common type which,
        // in case of the non-relational operators, also becomes the result type of the operation.
        // Binary numeric promotion consists of applying the following rules, in the order they appear here:
        //
        // * If either operand is of type decimal, the other operand is converted to type decimal,
        //   or a binding-time error occurs if the other operand is of type float or double.
        // * Otherwise, if either operand is of type double, the other operand is converted to type double.
        // * Otherwise, if either operand is of type float, the other operand is converted to type float.
        // * Otherwise, if either operand is of type ulong, the other operand is converted to type ulong,
        //   or a binding-time error occurs if the other operand is of type sbyte, short, int, or long.
        // * Otherwise, if either operand is of type long, the other operand is converted to type long.
        // * Otherwise, if either operand is of type uint and the other operand is of type sbyte, short, or int,
        //   both operands are converted to type long.
        // * Otherwise, if either operand is of type uint, the other operand is converted to type uint.
        // * Otherwise, both operands are converted to type int.
        //
        // For a lifted operator, the rules apply to the underlying types, and both operands are converted
        // to the nullable form of the resulting type.

        var lhsType = lhs.Type.GetNonNullableType();
        var rhsType = rhs.Type.GetNonNullableType();

        if (!TypeUtils.IsNumeric(lhsType) || !TypeUtils.IsNumeric(rhsType))
            return;

        var type = GetPromotedType(lhsType, rhsType);
        if (type is null)
            Error.NonApplicableBinaryOperator(op, lhs.Type, rhs.Type);

        var lifted = lhs.Type.IsNullable() || rhs.Type.IsNullable();

        lhs = ConvertOperand(lhs, type, lifted);
        rhs = ConvertOperand(rhs, type, lifted);

        static Type? GetPromotedType(Type x, Type y)
        {
            if (x == typeof(decimal) || y == typeof(decimal))
                return IsFloatingPoint(x) || IsFloatingPoint(y) ? null : typeof(decimal);

            if (x == typeof(double) || y == typeof(double))
                return typeof(double);

            if (x == typeof(float) || y == typeof(float))
                return typeof(float);

            if (x == typeof(ulong) || y == typeof(ulong))
                return IsSignedInteger(x) || IsSignedInteger(y) ? null : typeof(ulong);

            if (x == typeof(long) || y == typeof(long))
                return typeof(long);

            // Neither operand is of type long here, so IsSignedInteger matches only sbyte, short, or int,
            // as the uint rule requires.
            if (x == typeof(uint) || y == typeof(uint))
                return IsSignedInteger(x) || IsSignedInteger(y) ? typeof(long) : typeof(uint);

            return typeof(int);
        }

        static bool IsFloatingPoint(Type type) =>
            type == typeof(float) || type == typeof(double);

        static bool IsSignedInteger(Type type) =>
            type == typeof(sbyte) || type == typeof(short) || type == typeof(int) || type == typeof(long);
    }

    private static Func<Expression, Expression, Expression> ResolveBinaryOperatorFactory(string @operator)
    {
        return @operator switch
        {
            "*" => Expression.Multiply,
            "/" => Expression.Divide,
            "%" => Expression.Modulo,
            "+" => Expression.Add,
            "-" => Expression.Subtract,
            "<<" => Expression.LeftShift,
            ">>" => Expression.RightShift,
            ">>>" => Expression.RightShift,
            "<" => Expression.LessThan,
            ">" => Expression.GreaterThan,
            "<=" => Expression.LessThanOrEqual,
            ">=" => Expression.GreaterThanOrEqual,
            "==" => Expression.Equal,
            "!=" => Expression.NotEqual,
            "&" => Expression.And,
            "^" => Expression.ExclusiveOr,
            "|" => Expression.Or,
            "&&" => Expression.AndAlso,
            "||" => Expression.OrElse,
            _ => throw new NotSupportedException($"Operator '{@operator}' is not supported.")
        };
    }

    #region Inner type: OperatorCandidate

    /// <summary>
    /// Represents a user-defined operator applicable to an operand of a struct type and the null literal.
    /// </summary>
    /// <param name="Method">The method that implements the operator.</param>
    /// <param name="OperandType">The parameter type for the struct operand in the form in which the operator applies.</param>
    /// <param name="LiteralType">The parameter type for the null literal in the form in which the operator applies.</param>
    /// <param name="IsLifted"><see langword="true" /> if the operator applies in its lifted form.</param>
    private readonly record struct OperatorCandidate(MethodInfo Method, Type OperandType, Type LiteralType, bool IsLifted);

    #endregion
}
