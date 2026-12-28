using System.Reflection;

namespace Ramstack.Parsing.Internal;

/// <summary>
/// Provides type utility methods.
/// </summary>
internal static class TypeUtils
{
    private static ReadOnlySpan<Primitives> PrimitiveConversions =>
    [
        /* Empty    */  0,
        /* Object   */  0,
        /* DBNull   */  0,
        /* Boolean  */  Primitives.Boolean,
        /* Char     */  Primitives.Char    | Primitives.UInt16 | Primitives.UInt32 | Primitives.Int32  | Primitives.UInt64 | Primitives.Int64  | Primitives.Single |  Primitives.Double | Primitives.Decimal,
        /* SByte    */  Primitives.SByte   | Primitives.Int16  | Primitives.Int32  | Primitives.Int64  | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* Byte     */  Primitives.Byte    | Primitives.UInt16 | Primitives.Int16  | Primitives.UInt32 | Primitives.Int32  | Primitives.UInt64 |  Primitives.Int64 |  Primitives.Single |  Primitives.Double | Primitives.Decimal,
        /* Int16    */  Primitives.Int16   | Primitives.Int32  | Primitives.Int64  | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* UInt16   */  Primitives.UInt16  | Primitives.UInt32 | Primitives.Int32  | Primitives.UInt64 | Primitives.Int64  | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* Int32    */  Primitives.Int32   | Primitives.Int64  | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* UInt32   */  Primitives.UInt32  | Primitives.UInt64 | Primitives.Int64  | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* Int64    */  Primitives.Int64   | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* UInt64   */  Primitives.UInt64  | Primitives.Single | Primitives.Double | Primitives.Decimal,
        /* Single   */  Primitives.Single  | Primitives.Double,
        /* Double   */  Primitives.Double,
        /* Decimal  */  Primitives.Decimal,
        /* DateTime */  Primitives.DateTime,
        /* Unknown  */  0,
        /* String   */  Primitives.String
    ];

    /// <summary>
    /// Determines whether the <paramref name="type" /> is a numeric type.
    /// </summary>
    /// <param name="type">The <see cref="Type" /> to test.</param>
    /// <returns>
    /// <see langword="true" /> if <paramref name="type" /> is a numeric type; otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// Besides the integer types checked by <see cref="IsInteger" />, the numeric types are
    /// <see cref="char" />, <see cref="float" />, <see cref="double" />, and <see cref="decimal" />.
    /// Enum types are not numeric.
    /// </remarks>
    public static bool IsNumeric(Type type)
    {
        if (!type.IsEnum)
        {
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.Char:
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.Int32:
                case TypeCode.Int64:
                case TypeCode.Double:
                case TypeCode.Single:
                case TypeCode.UInt16:
                case TypeCode.UInt32:
                case TypeCode.UInt64:
                case TypeCode.Decimal:
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether the specified type represents an integer type.
    /// </summary>
    /// <param name="type">The <see cref="Type" /> to evaluate.</param>
    /// <returns>
    /// <see langword="true" /> if the type is an integer type (signed or unsigned); otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// This method checks for the following integer types:
    /// <list type="bullet">
    ///   <item><description><see cref="TypeCode.SByte" /></description></item>
    ///   <item><description><see cref="TypeCode.Byte" /></description></item>
    ///   <item><description><see cref="TypeCode.Int16" /></description></item>
    ///   <item><description><see cref="TypeCode.UInt16" /></description></item>
    ///   <item><description><see cref="TypeCode.Int32" /></description></item>
    ///   <item><description><see cref="TypeCode.UInt32" /></description></item>
    ///   <item><description><see cref="TypeCode.Int64" /></description></item>
    ///   <item><description><see cref="TypeCode.UInt64" /></description></item>
    /// </list>
    /// </remarks>
    public static bool IsInteger(Type type)
    {
        if (!type.IsEnum)
        {
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    return true;
            }
        }

        return false;
    }


    /// <summary>
    /// Determines whether an implicit identity or numeric conversion exists
    /// from <paramref name="source" /> to <paramref name="target" />.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// <see langword="true" /> if the conversion exists; otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// Only primitive types, <see cref="decimal" />, <see cref="string" />, and <see cref="DateTime" /> are considered;
    /// for other types, including enum types, the method returns <see langword="false" />.
    /// </remarks>
    public static bool CanConvertPrimitive(Type source, Type target)
    {
        // Type.GetTypeCode returns the code of the underlying type for an enum,
        // so without this check a number would convert to any enum and back.
        if (source.IsEnum || target.IsEnum)
            return false;

        if ((source == typeof(IntPtr) && target == typeof(IntPtr))
            || (source == typeof(UIntPtr) && target == typeof(UIntPtr)))
            return true;

        var s = PrimitiveConversions[(int)Type.GetTypeCode(source)];
        var t = (Primitives)(1 << (int)Type.GetTypeCode(target));

        return (s & t) != 0;
    }

    /// <summary>
    /// Determines whether a value of type <paramref name="source" /> can be assigned to type <paramref name="target" />
    /// by the rules of C#.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// <see langword="true" /> if an identity, implicit reference, or boxing conversion exists, or if
    /// <paramref name="target" /> is the nullable form of <paramref name="source" />; otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// The method differs from <see cref="Type.IsAssignableFrom" /> only for arrays and for variant type arguments.
    /// The CLR does not distinguish array elements of integer and enum types of the same size, so it assigns
    /// an <see cref="int" /> array to a <see cref="uint" /> array and reinterprets the elements.
    /// </remarks>
    public static bool CanAssign(Type source, Type target)
    {
        //
        // 10.2.8 Implicit reference conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1028-implicit-reference-conversions
        //
        // * From an array_type S with an element type Sᵢ to an array_type T with an element type Tᵢ, provided all of
        //   the following are true:
        //   * S and T differ only in element type. In other words, S and T have the same number of dimensions.
        //   * An implicit reference conversion exists from Sᵢ to Tᵢ.
        // * From a single-dimensional array type S[] to System.Collections.Generic.IList<T>,
        //   System.Collections.Generic.IReadOnlyList<T>, and their base interfaces, provided that there is
        //   an implicit identity or reference conversion from S to T.
        // * From any reference_type to an interface or delegate type T if it has an implicit identity or reference
        //   conversion to an interface or delegate type T₀ and T₀ is variance-convertible (§19.2.3.3) to T.
        //
        if (source == target)
            return true;

        // The CLR accepts every conversion that C# does, so only the types it accepts are checked further.
        if (!target.IsAssignableFrom(source))
            return false;

        if (target.IsArray)
            return CanAssignTypeArgument(source.GetElementType()!, target.GetElementType()!);

        if (!target.IsGenericType || !target.IsInterface && !target.IsSubclassOf(typeof(Delegate)))
            return true;

        // All generic interfaces of an array have a single type argument, the type of its elements.
        if (source.IsArray)
            return CanAssignTypeArgument(source.GetElementType()!, target.GetGenericArguments()[0]);

        return source.GetInterfaces()
            .Append(source)
            .Any(type => IsVarianceConvertible(type, target));

        static bool IsVarianceConvertible(Type source, Type target)
        {
            var definition = target.GetGenericTypeDefinition();
            if (!source.IsGenericType || source.GetGenericTypeDefinition() != definition)
                return false;

            var parameters = definition.GetGenericArguments();
            var sourceArguments = source.GetGenericArguments();
            var targetArguments = target.GetGenericArguments();

            for (var i = 0; i < parameters.Length; i++)
            {
                var (from, to) = (sourceArguments[i], targetArguments[i]);

                var convertible = (parameters[i].GenericParameterAttributes & GenericParameterAttributes.VarianceMask) switch
                {
                    GenericParameterAttributes.Covariant => CanAssignTypeArgument(from, to),
                    GenericParameterAttributes.Contravariant => CanAssignTypeArgument(to, from),
                    _ => from == to
                };

                if (!convertible)
                    return false;
            }

            return true;
        }

        // An array element or a variant type argument allows only an identity or reference conversion.
        static bool CanAssignTypeArgument(Type source, Type target) =>
            source == target || !source.IsValueType && CanAssign(source, target);
    }

    /// <summary>
    /// Attempts to find an implicit conversion operator declared in the source type.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// The conversion operator, or <see langword="null" /> if <paramref name="source" /> does not declare
    /// an implicit conversion to <paramref name="target" />.
    /// </returns>
    public static MethodInfo? FindConversionOperator(Type source, Type target)
    {
        const BindingFlags BindingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var methods = source.GetMethods(BindingFlags);

        foreach (var mi in methods)
        {
            if (mi.Name != "op_Implicit" || mi.ReturnType != target)
                continue;

            if (mi.GetParameters()[0].ParameterType.GetNonRefType() == source)
                return mi;
        }

        return null;
    }

    /// <summary>
    /// Determines whether an implicit conversion exists from <paramref name="source" /> to <paramref name="target" />.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// <see langword="true" /> if the conversion exists; otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// The identity, numeric, nullable, reference, and boxing conversions are considered, as well as
    /// the user-defined implicit conversions and their lifted forms. The most specific conversion operator
    /// is not determined, so a user-defined conversion that C# rejects as ambiguous is considered to exist.
    /// </remarks>
    public static bool HasImplicitConversion(Type source, Type target) =>
        HasStandardImplicitConversion(source, target) || HasUserDefinedImplicitConversion(source, target);

    /// <summary>
    /// Determines whether a standard implicit conversion exists from <paramref name="source" />
    /// to <paramref name="target" />.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// <see langword="true" /> if the conversion exists; otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// The identity, numeric, nullable, reference, and boxing conversions are considered.
    /// </remarks>
    public static bool HasStandardImplicitConversion(Type source, Type target)
    {
        if (source == target)
            return true;

        var sourceType = source.GetNonNullableType();
        var targetType = target.GetNonNullableType();

        // Reference and boxing conversions.
        // A value of a nullable type is boxed as a value of its underlying type.
        if (!target.IsValueType)
            return CanAssign(sourceType, target);

        // A value of a nullable type converts only to a nullable type.
        // A conversion between the underlying types also applies to their nullable forms.
        if (source.IsNullable() && !target.IsNullable())
            return false;

        return sourceType == targetType || CanConvertPrimitive(sourceType, targetType);
    }

    /// <summary>
    /// Determines whether a user-defined implicit conversion exists from <paramref name="source" />
    /// to <paramref name="target" />.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// <see langword="true" /> if an applicable conversion operator or its lifted form exists;
    /// otherwise, <see langword="false" />.
    /// </returns>
    private static bool HasUserDefinedImplicitConversion(Type source, Type target)
    {
        //
        // 10.5.3 Evaluation of user-defined conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1053-evaluation-of-user-defined-conversions
        //
        // If a standard implicit conversion (§10.4.2) exists from a type A to a type B, and if neither A nor B are
        // interface_types, then A is said to be encompassed by B, and B is said to encompass A.
        //
        // 10.5.4 User-defined implicit conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1054-user-defined-implicit-conversions
        //
        // * If S or T are nullable value types, let Sᵢ and Tᵢ be their underlying types, otherwise let Sᵢ and Tᵢ
        //   be S and T, respectively.
        // * If Sᵢ or Tᵢ are type parameters, let S₀ and T₀ be their effective base classes, otherwise let S₀ and T₀
        //   be Sᵢ and Tᵢ, respectively.
        // * Find the set of types, D₁, from which user-defined conversion operators will be considered. This set
        //   consists of S₀ (if S₀ exists and is a class or struct), the base classes of S₀ (if S₀ exists and is
        //   a class), and T₀ (if T₀ is a class or struct).
        // * Find the set of applicable user-defined and lifted conversion operators, U₁. This set consists of
        //   the user-defined and lifted implicit conversion operators declared by the classes or structs in D₁
        //   that convert from a type encompassing E to a type encompassed by T.
        //
        // 10.6.2 Lifted conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1062-lifted-conversions
        //
        // Given a user-defined conversion operator that converts from a non-nullable value type S to a non-nullable
        // value type T, a lifted conversion operator exists that converts from S? to T?.
        //
        if (source.IsInterface || target.IsInterface)
            return false;

        for (var type = source.GetNonNullableType(); type is not null; type = type.BaseType)
            if (DeclaresApplicableOperator(type))
                return true;

        return DeclaresApplicableOperator(target.GetNonNullableType());

        bool DeclaresApplicableOperator(Type declaringType)
        {
            const BindingFlags BindingFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

            foreach (var method in declaringType.GetMethods(BindingFlags))
            {
                if (method.Name != "op_Implicit" || method.GetParameters() is not [var parameter])
                    continue;

                var operandType = parameter.ParameterType.GetNonRefType();
                var resultType = method.ReturnType;

                if (HasStandardImplicitConversion(source, operandType)
                    && HasStandardImplicitConversion(resultType, target))
                    return true;

                if (IsLiftable(operandType) && IsLiftable(resultType)
                    && HasStandardImplicitConversion(source, operandType.MakeNullableType())
                    && HasStandardImplicitConversion(resultType.MakeNullableType(), target))
                    return true;
            }

            return false;
        }

        // A ref struct cannot be the underlying type of a nullable type.
        static bool IsLiftable(Type type) =>
            type.IsValueType && !type.IsNullable() && !type.IsByRefLike;
    }

    /// <summary>
    /// Finds the user-defined implicit conversion operator that converts the null literal to a non-nullable value type.
    /// </summary>
    /// <param name="type">The non-nullable value type to convert to.</param>
    /// <returns>
    /// The conversion operator that C# applies, several operators if the conversion is ambiguous, or none
    /// if the null literal does not convert to <paramref name="type" />.
    /// </returns>
    public static List<MethodInfo> FindNullLiteralConversionOperators(Type type)
    {
        //
        // 10.5.4 User-defined implicit conversions
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/conversions#1054-user-defined-implicit-conversions
        //
        // * Find the set of types, D₁, from which user-defined conversion operators will be considered. This set
        //   consists of S₀ (if S₀ exists and is a class or struct), the base classes of S₀ (if S₀ exists and is
        //   a class), and T₀ (if T₀ is a class or struct).
        // * Find the set of applicable user-defined and lifted conversion operators, U₁. This set consists of
        //   the user-defined and lifted implicit conversion operators declared by the classes or structs in D₁
        //   that convert from a type encompassing E to a type encompassed by T.
        // * Find the most-specific source type, Sₓ, of the operators in U:
        //   * If S exists and any of the operators in U convert from S, then Sₓ is S.
        //   * Otherwise, Sₓ is the most-encompassed type in the combined set of source types of the operators in U.
        //     If exactly one most-encompassed type cannot be found, then the conversion is ambiguous and
        //     a compile-time error occurs.
        //

        // The null literal has no type, so only the operators declared in T are considered. Of the types other than
        // interfaces, the null literal converts to reference types and nullable value types, and only T converts
        // to T, so the operator converts from such a type to T. A lifted operator converts to T?, which does not
        // convert to T.
        const BindingFlags BindingFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var operators = new List<MethodInfo>();

        foreach (var method in type.GetMethods(BindingFlags))
        {
            if (method.Name != "op_Implicit" || method.ReturnType != type || method.GetParameters() is not [var parameter])
                continue;

            var source = parameter.ParameterType.GetNonRefType();
            var acceptsNull = source.IsValueType
                ? source.IsNullable()
                : source is { IsInterface: false, IsPointer: false };

            if (acceptsNull)
                operators.Add(method);
        }

        if (operators.Count < 2)
            return operators;

        // The most-encompassed source type converts to each of the others.
        foreach (var method in operators)
            if (operators.TrueForAll(m => HasStandardImplicitConversion(GetSourceType(method), GetSourceType(m))))
                return [method];

        // The conversion is ambiguous. A conversion from a type to which another source type converts is not returned,
        // since the conversion from that other type is more specific.
        return operators.FindAll(m1 =>
            !operators.Exists(m2 => m1 != m2 && HasStandardImplicitConversion(GetSourceType(m2), GetSourceType(m1))));

        static Type GetSourceType(MethodInfo method) =>
            method.GetParameters()[0].ParameterType.GetNonRefType();
    }

    /// <summary>
    /// Finds the user-defined implicit conversion operator that converts a value of the source type to the target type
    /// with no conversion before it.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// The conversion operator, several operators if the conversion is ambiguous, or none if no operator
    /// converts the value with no conversion before it.
    /// </returns>
    /// <remarks>
    /// The operator converts from the source type or, in its lifted form, from the nullable form of its parameter type,
    /// and converts to the target type or to its underlying type, followed by the conversion to the target type.
    /// The operators that require other conversions are not considered, so the result may differ from C#
    /// if such operators are applicable as well.
    /// </remarks>
    public static List<MethodInfo> FindImplicitConversionOperators(Type source, Type target)
    {
        // As in C# (10.5.4 User-defined implicit conversions), the operators declared in the source and target types
        // are considered, and an operator that converts from the source type to the target type is the most specific.
        const BindingFlags BindingFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var sourceType = source.GetNonNullableType();
        var targetType = target.GetNonNullableType();

        var exact = new List<MethodInfo>();
        var others = new List<MethodInfo>();

        Collect(sourceType);
        if (targetType != sourceType)
            Collect(targetType);

        return exact.Count != 0 ? exact : others;

        void Collect(Type declaringType)
        {
            foreach (var method in declaringType.GetMethods(BindingFlags))
            {
                if (method.Name != "op_Implicit" || method.GetParameters() is not [var parameter])
                    continue;

                var operandType = parameter.ParameterType.GetNonRefType();
                var resultType = method.ReturnType;

                // For a target type T?, an operator that converts to T is followed by the conversion to T?, and
                // for a source type S?, an operator that converts from S to T applies in its lifted form.
                if (operandType == source && resultType == target)
                    exact.Add(method);
                else if (target.IsNullable() && resultType == targetType
                    && (operandType == source || operandType == sourceType && source.IsNullable()))
                    others.Add(method);
            }
        }
    }

    /// <summary>
    /// Finds the user-defined operator with <see langword="in" /> parameters that
    /// <see cref="System.Linq.Expressions.Expression" /> would apply to operands of the specified types
    /// if the parameters were passed by value.
    /// </summary>
    /// <param name="name">The name of the method that implements the operator, such as <c>op_Addition</c>.</param>
    /// <param name="types">The types of the operands.</param>
    /// <returns>
    /// The operator, or <see langword="null" /> if no operator with <see langword="in" /> parameters applies,
    /// several of them apply, or an operator with parameters passed by value applies as well.
    /// </returns>
    public static MethodInfo? FindInParameterOperator(string name, Type[] types)
    {
        // Expression finds an operator by the types of the operands but skips one whose parameters are passed
        // by reference, as with the 'in' modifier. Such an operator is found here by the same rules, except that
        // reference types are matched by the rules of C# rather than those of the CLR: it is declared
        // in the non-nullable type of an operand, and its parameter types match the types of the operands or,
        // for the lifted form, their non-nullable types. As in C#, an operator with parameters passed by value
        // is better than the same operator with 'in' parameters, and Expression finds it by itself.
        var operators = FindOperators(types);
        if (operators.Count == 0 && Array.TrueForAll(types, t => t.IsNullable()))
            operators = FindOperators(Array.ConvertAll(types, t => t.GetNonNullableType()));

        if (operators is [var method] && Array.Exists(method.GetParameters(), p => p.ParameterType.IsByRef))
            return method;

        return null;

        List<MethodInfo> FindOperators(Type[] operandTypes)
        {
            const BindingFlags BindingFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

            var result = new List<MethodInfo>();

            foreach (var type in types.Select(t => t.GetNonNullableType()).Distinct())
            {
                foreach (var member in type.GetMember(name, MemberTypes.Method, BindingFlags))
                {
                    var mi = (MethodInfo)member;
                    var parameters = mi.GetParameters();

                    if (parameters.Length == operandTypes.Length
                        && Array.TrueForAll(parameters, p => IsAssignable(p.ParameterType.GetNonRefType(), operandTypes[p.Position])))
                        result.Add(mi);
                }

                if (result.Count != 0)
                    break;
            }

            return result;
        }

        // Expression requires the identity conversion or an implicit reference conversion.
        static bool IsAssignable(Type parameterType, Type operandType)
        {
            if (parameterType == operandType)
                return true;

            return !parameterType.IsValueType && !operandType.IsValueType && CanAssign(operandType, parameterType);
        }
    }

    /// <summary>
    /// Finds the user-defined conversion operator with an <see langword="in" /> parameter that
    /// <see cref="System.Linq.Expressions.Expression" /> would apply to convert a value of the source type
    /// to the target type if the parameter were passed by value.
    /// </summary>
    /// <param name="source">The type to convert from.</param>
    /// <param name="target">The type to convert to.</param>
    /// <returns>
    /// The conversion operator, or <see langword="null" /> if no conversion operator with an <see langword="in" />
    /// parameter applies, or a conversion operator with a parameter passed by value applies first.
    /// </returns>
    public static MethodInfo? FindInParameterConversionOperator(Type source, Type target)
    {
        // Expression finds a conversion operator by the source and target types but skips one whose parameter is passed
        // by reference, as with the 'in' modifier. Such an operator is found here by the same rules: it is declared
        // in the non-nullable source or target type and converts the source type to the target type or, for the lifted
        // form, the non-nullable source type to the non-nullable target type or to the target type.
        var sourceType = source.GetNonNullableType();
        var targetType = target.GetNonNullableType();

        var method = Find(source, target);
        if (method is null && (source != sourceType || target != targetType))
            method = Find(sourceType, targetType) ?? Find(sourceType, target);

        if (method is not null && method.GetParameters()[0].ParameterType.IsByRef)
            return method;

        return null;

        MethodInfo? Find(Type from, Type to) =>
            FindDeclared(sourceType, from, to) ?? FindDeclared(targetType, from, to);

        static MethodInfo? FindDeclared(Type declaringType, Type from, Type to)
        {
            const BindingFlags BindingFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

            foreach (var method in declaringType.GetMethods(BindingFlags))
            {
                if (method.Name is "op_Implicit" or "op_Explicit"
                    && method.ReturnType == to
                    && method.GetParameters() is [var parameter]
                    && parameter.ParameterType.GetNonRefType() == from)
                    return method;
            }

            return null;
        }
    }

    /// <summary>
    /// Determines whether <paramref name="type1" /> is a better conversion target than <paramref name="type2" />,
    /// as defined by C# for overload resolution.
    /// </summary>
    /// <param name="type1">The first type.</param>
    /// <param name="type2">The second type.</param>
    /// <returns>
    /// <see langword="true" /> if <paramref name="type1" /> is a better conversion target;
    /// otherwise, <see langword="false" />.
    /// </returns>
    public static bool IsBetterConversionTarget(Type type1, Type type2)
    {
        //
        // 12.6.4.7 Better conversion target
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12647-better-conversion-target
        //
        // Given two types T₁ and T₂, T₁ is a better conversion target than T₂ if one of the following holds:
        //
        // * An implicit conversion from T₁ to T₂ exists and no implicit conversion from T₂ to T₁ exists
        // * T₁ is S₁ or S₁? where S₁ is a signed integral type, and T₂ is S₂ or S₂? where S₂ is an unsigned integral type.
        //   Specifically:
        //   * S₁ is sbyte and S₂ is byte, ushort, uint, nuint, or ulong
        //   * S₁ is short and S₂ is ushort, uint, nuint, or ulong
        //   * S₁ is int and S₂ is uint, nuint, or ulong
        //   * S₁ is nint and S₂ is nuint or ulong
        //   * S₁ is long and S₂ is nuint or ulong
        //
        var convertible = HasImplicitConversion(type1, type2);
        if (convertible != HasImplicitConversion(type2, type1))
            return convertible;

        // The C# compiler applies the second rule to any signed and unsigned types, not only to the listed pairs.
        // The difference shows with nullable types: ushort? does not convert to int, so int is better than ushort?.
        return IsSignedIntegral(type1.GetNonNullableType())
            && IsUnsignedIntegral(type2.GetNonNullableType());

        static bool IsSignedIntegral(Type type) =>
            type == typeof(sbyte)
            || type == typeof(short)
            || type == typeof(int)
            || type == typeof(nint)
            || type == typeof(long);

        static bool IsUnsignedIntegral(Type type) =>
            type == typeof(byte)
            || type == typeof(ushort)
            || type == typeof(uint)
            || type == typeof(nuint)
            || type == typeof(ulong);
    }

    #region Inner type: Primitives

    [Flags]
    private enum Primitives
    {
        Boolean = 1 << TypeCode.Boolean,
        Char = 1 << TypeCode.Char,
        SByte = 1 << TypeCode.SByte,
        Byte = 1 << TypeCode.Byte,
        Int16 = 1 << TypeCode.Int16,
        UInt16 = 1 << TypeCode.UInt16,
        Int32 = 1 << TypeCode.Int32,
        UInt32 = 1 << TypeCode.UInt32,
        Int64 = 1 << TypeCode.Int64,
        UInt64 = 1 << TypeCode.UInt64,
        Single = 1 << TypeCode.Single,
        Double = 1 << TypeCode.Double,
        Decimal = 1 << TypeCode.Decimal,
        DateTime = 1 << TypeCode.DateTime,
        String = 1 << TypeCode.String
    }

    #endregion
}
