using System.Reflection;

namespace Ramstack.Parsing.Internal;

/// <summary>
/// Provides helper methods for throwing exceptions during expression parsing.
/// </summary>
internal static class Error
{
    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating an unresolved symbol.
    /// </summary>
    /// <param name="identifier">The <see cref="Identifier" /> that could not be resolved.</param>
    [DoesNotReturn]
    public static void CannotResolveSymbol(Identifier identifier) =>
        throw new ParseErrorException($"Cannot resolve symbol '{identifier}'.");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating that no method with the specified name
    /// accepts the specified arguments.
    /// </summary>
    /// <param name="name">The <see cref="Identifier" /> representing the name of the method.</param>
    /// <param name="argumentTypes">The types of the arguments, with <see langword="null" /> for the null literal.</param>
    [DoesNotReturn]
    public static void CannotResolveMethod(Identifier name, IEnumerable<Type?> argumentTypes) =>
        throw new ParseErrorException($"Cannot resolve method '{name}({FormatTypes(argumentTypes)})'.");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating that no indexer of the specified type
    /// accepts the specified arguments.
    /// </summary>
    /// <param name="type">The <see cref="Type" /> of the indexed expression.</param>
    /// <param name="argumentTypes">The types of the arguments, with <see langword="null" /> for the null literal.</param>
    [DoesNotReturn]
    public static void CannotResolveIndexer(Type type, IEnumerable<Type?> argumentTypes) =>
        throw new ParseErrorException($"Cannot resolve indexer '{type}.this[{FormatTypes(argumentTypes)}]'.");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating an identifier was expected.
    /// </summary>
    /// <param name="expr">The <see cref="Expr" /> encountered where an identifier was expected.</param>
    [DoesNotReturn]
    public static void IdentifierExpected(Expr expr) =>
        throw new ParseErrorException($"Identifier expected (expression: {expr}).");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a method name was expected.
    /// </summary>
    /// <param name="expr">The <see cref="Expr" /> encountered where a method name was expected.</param>
    [DoesNotReturn]
    public static void MethodNameExpected(Expr expr) =>
        throw new ParseErrorException($"Method name expected (expression: {expr}).");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a non-invocable member was used like a method.
    /// </summary>
    /// <param name="expr">The <see cref="Expr" /> representing the non-invocable member.</param>
    [DoesNotReturn]
    public static void NonInvocableMember(Expr expr) =>
        throw new ParseErrorException($"Non-invocable member '{expr}' cannot be used like a method.");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a delegate cannot be invoked with the specified arguments.
    /// </summary>
    /// <param name="type">The <see cref="Type" /> of the delegate.</param>
    [DoesNotReturn]
    public static void InvalidDelegateArguments(Type type) =>
        throw new ParseErrorException($"Delegate '{type}' has some invalid arguments.");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a unary operator cannot be applied to an operand.
    /// </summary>
    /// <param name="expr">The <see cref="Expr.Unary" /> containing the operator.</param>
    /// <param name="operandType">The <see cref="Type" /> of the operand.</param>
    [DoesNotReturn]
    public static void NonApplicableUnaryOperator(Expr.Unary expr, Type operandType)
    {
        var message = $"Unary operator '{expr.Operator}' cannot be applied to operand of type '{operandType}'.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a binary operator cannot be applied to its operands.
    /// </summary>
    /// <param name="op">The <see cref="Identifier" /> representing the binary operator.</param>
    /// <param name="left">The <see cref="Type" /> of the left operand.</param>
    /// <param name="right">The <see cref="Type" /> of the right operand.</param>
    [DoesNotReturn]
    public static void NonApplicableBinaryOperator(Identifier op, Type left, Type right)
    {
        var message = $"Operator '{op}' cannot be applied to operands of type '{left}' and '{right}'.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating the conditional operator cannot be applied to its branches
    /// because they have no common type.
    /// </summary>
    /// <param name="ifTrue">The <see cref="Type" /> of the true branch, or <see langword="null" /> for the null literal.</param>
    /// <param name="ifFalse">The <see cref="Type" /> of the false branch, or <see langword="null" /> for the null literal.</param>
    [DoesNotReturn]
    public static void NonApplicableConditionalOperator(Type? ifTrue, Type? ifFalse)
    {
        var message = $"Operator '?:' cannot be applied to operands of type '{ifTrue?.ToString() ?? "<null>"}' and '{ifFalse?.ToString() ?? "<null>"}'.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating an implicit type conversion is not possible.
    /// </summary>
    /// <param name="operandType">The source <see cref="Type" /> of the operand.</param>
    /// <param name="conversionType">The target <see cref="Type" /> for the conversion.</param>
    [DoesNotReturn]
    public static void MissingImplicitConversion(Type operandType, Type conversionType)
    {
        var message = $"Cannot implicitly convert type '{operandType}' to '{conversionType}'.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating the member access operator cannot be applied
    /// to the null literal.
    /// </summary>
    [DoesNotReturn]
    public static void NullLiteralMemberAccess() =>
        throw new ParseErrorException("Operator '.' cannot be applied to operand of type '<null>'.");

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating indexing cannot be applied to a type.
    /// </summary>
    /// <param name="type">The <see cref="Type" /> that does not support indexing,
    /// or <see langword="null" /> for the null literal.</param>
    [DoesNotReturn]
    public static void NonIndexingType(Type? type)
    {
        var message = $"Cannot apply indexing with [] to an expression of type '{type?.ToString() ?? "<null>"}'.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a property or indexer cannot be read
    /// because it has no get accessor.
    /// </summary>
    /// <param name="property">The <see cref="PropertyInfo" /> of the property or indexer.</param>
    [DoesNotReturn]
    public static void MissingGetAccessor(PropertyInfo property)
    {
        var message = $"The property or indexer '{FormatProperty(property)}' cannot be used in this context because it lacks the get accessor.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating a property or indexer cannot be read
    /// because its get accessor is not public.
    /// </summary>
    /// <param name="property">The <see cref="PropertyInfo" /> of the property or indexer.</param>
    [DoesNotReturn]
    public static void InaccessibleGetAccessor(PropertyInfo property)
    {
        var message = $"The property or indexer '{FormatProperty(property)}' cannot be used in this context because the get accessor is inaccessible.";
        throw new ParseErrorException(message);
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> indicating an ambiguous match among multiple candidates.
    /// </summary>
    /// <param name="candidates">The collection of <see cref="MemberInfo" /> objects representing ambiguous matches.</param>
    [DoesNotReturn]
    public static void AmbiguousMatch(IEnumerable<MemberInfo> candidates)
    {
        var names = string.Join("\r\n    ", candidates.Select(c => $"{c} (in {c.DeclaringType})"));
        throw new ParseErrorException($"Ambiguous match found:\r\n    {names}");
    }

    /// <summary>
    /// Throws a <see cref="ParseErrorException" /> with a custom error message.
    /// </summary>
    /// <param name="message">The custom error message, or <see langword="null" /> for a default message.</param>
    /// <exception cref="ParseErrorException">Always thrown with the specified <paramref name="message" />.</exception>
    [DoesNotReturn]
    public static void Throw(string? message) =>
        throw new ParseErrorException(message);

    /// <summary>
    /// Formats a property as its declaring type and name, or an indexer as its declaring type and parameter types,
    /// as in <c>T.Name</c> or <c>T.this[System.Int32]</c>.
    /// </summary>
    /// <param name="property">The <see cref="PropertyInfo" /> of the property or indexer.</param>
    /// <returns>
    /// The formatted name.
    /// </returns>
    private static string FormatProperty(PropertyInfo property)
    {
        var parameters = property.GetIndexParameters();

        return parameters.Length == 0
            ? $"{property.DeclaringType}.{property.Name}"
            : $"{property.DeclaringType}.this[{FormatTypes(parameters.Select(p => p.ParameterType))}]";
    }

    private static string FormatTypes(IEnumerable<Type?> types) =>
        string.Join(", ", types.Select(t => t?.ToString() ?? "<null>"));
}
