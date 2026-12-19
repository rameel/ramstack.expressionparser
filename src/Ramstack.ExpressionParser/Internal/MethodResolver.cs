//
// This file is based on the System.DefaultBinder class from the .NET Foundation.
// The original implementation is licensed under the MIT license.
//
// Source: https://source.dot.net/#System.Private.CoreLib/src/libraries/System.Private.CoreLib/src/System/DefaultBinder.cs
//

using System.Reflection;

namespace Ramstack.Parsing.Internal;

/// <summary>
/// Provides methods for resolving a method from a set of candidate methods based on the specified argument types.
/// </summary>
internal static class MethodResolver
{
    /// <summary>
    /// Resolves the method from the specified candidates that best matches the specified argument types.
    /// </summary>
    /// <param name="match">The candidate methods.</param>
    /// <param name="argumentTypes">The argument types used to locate a matching method.</param>
    /// <param name="ambiguousMethods">When this method returns, contains the methods among which the choice
    /// is ambiguous, or an empty array if it is not. A method that matches worse than another one is not included.</param>
    /// <returns>
    /// The method that best matches the argument types, or <see langword="null" /> if no candidate
    /// accepts the argument types or none of them matches better than all the others.
    /// </returns>
    /// <remarks>
    /// As in C#, the method is chosen only among the applicable methods of the most derived types:
    /// an applicable method declared in a base type of the type that declares another applicable
    /// method is not considered.
    /// </remarks>
    public static MethodBase? ResolveMethod(IReadOnlyList<MethodBase> match, Type[] argumentTypes, out MethodBase[] ambiguousMethods)
    {
        ambiguousMethods = [];

        if (match.Count == 0)
            throw new ArgumentException("Value cannot be an empty collection.");

        var candidates = match.ToArray();
        var parameterArrayTypes = new Type?[candidates.Length];

        // Find the method that matches...
        var currentIndex = 0;

        // Filter methods by parameter count and type
        for (var i = 0; i < candidates.Length; i++)
        {
            var paramArrayType = default(Type?);

            // Validate the parameters.
            var parameters = candidates[i].GetParameters();

            //
            // 12.6.4.2 Applicable function member
            // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/expressions#12642-applicable-function-member
            //
            // For each argument in A, one of the following is true:
            // * The parameter-passing modes are identical, and one of the following is true:
            //   * The parameter is a value parameter or parameter collection, and an implicit conversion (§10.2)
            //     exists from the argument expression to its type.
            //   * The parameter is an input, reference, or output parameter, and an identity conversion exists
            //     between the argument type and parameter type.
            // * The argument has value passing mode, the parameter is an input or ref readonly reference parameter,
            //   and an implicit conversion exists from the argument expression to the parameter type.
            //

            // An argument cannot have the 'ref' or 'out' modifier, so it always has value passing mode,
            // and a method with a 'ref' or 'out' parameter is not applicable.
            if (Array.Exists(parameters, static p => p.IsRefOrOut()))
                continue;

            // Match method by parameter count
            if (parameters.Length == 0)
            {
                // No formal parameters
                if (argumentTypes.Length != 0)
                    if ((candidates[i].CallingConvention & CallingConventions.VarArgs) == 0)
                        continue;

                // This is a valid routine so we move it up the candidates list.
                candidates[currentIndex++] = candidates[i];
                continue;
            }

            int j;
            if (parameters.Length > argumentTypes.Length)
            {
                // Shortage of provided parameters
                //
                // If the number of parameters is greater than the number of argumentTypes then
                // we are in the situation were we may be using default values.
                for (j = argumentTypes.Length; j < parameters.Length - 1; j++)
                {
                    if (parameters[j].DefaultValue == DBNull.Value)
                        break;
                }

                if (j != parameters.Length - 1)
                    continue;

                if (parameters[j].DefaultValue == DBNull.Value)
                {
                    if (!parameters[j].ParameterType.IsArray)
                        continue;

                    if (!parameters[j].IsDefined(typeof(ParamArrayAttribute), true))
                        continue;

                    paramArrayType = parameters[j].ParameterType.GetElementType();
                }
            }
            else if (parameters.Length < argumentTypes.Length)
            {
                // Excess provided parameters

                // Test for the ParamArray case
                var lastParameter = parameters[^1];
                var lastParameterType = lastParameter.ParameterType;

                if (!lastParameterType.IsArray
                    || !lastParameter.IsDefined(typeof(ParamArrayAttribute), true))
                    continue;

                paramArrayType = lastParameterType.GetElementType();
            }
            else
            {
                // Test for paramArray, save paramArray type
                var lastParameter = parameters[^1];
                var lastParameterType = lastParameter.ParameterType;

                if (lastParameterType.IsArray
                    && lastParameter.IsDefined(typeof(ParamArrayAttribute), true)
                    && !TypeUtils.CanAssign(argumentTypes[^1], lastParameterType))
                    paramArrayType = lastParameterType.GetElementType();
            }

            var argumentsToCheck = paramArrayType is null ? argumentTypes.Length : parameters.Length - 1;

            // Match method by parameter type
            for (j = 0; j < argumentsToCheck && j < argumentTypes.Length; j++)
            {
                // Classic argument coercion checks

                // get the formal type
                var parameterType = parameters[j].ParameterType.GetNonRefType();

                // the type is the same
                if (parameterType == argumentTypes[j])
                    continue;

                // the type is Object, so it will match everything
                if (parameterType == typeof(object))
                    continue;

                // now do a "classic" type check
                if (parameterType.IsPrimitive)
                {
                    if (!TypeUtils.CanConvertPrimitive(argumentTypes[j], parameterType))
                        break;
                }
                else
                {
                    //if (argumentTypes[j] == typeof(object))
                    //    continue;

                    if (!TypeUtils.CanAssign(argumentTypes[j], parameterType))
                    {
                        if (argumentTypes[j].IsCOMObject)
                            // ReSharper disable once PossibleMistakenSystemTypeArgument
                            if (parameterType.IsInstanceOfType(argumentTypes[j]))
                                continue;

                        break;
                    }
                }
            }

            if (paramArrayType is not null && j == parameters.Length - 1)
            {
                // Check that excess arguments can be placed in the param array
                for (; j < argumentTypes.Length; j++)
                {
                    if (paramArrayType.IsPrimitive)
                    {
                        if (!TypeUtils.CanConvertPrimitive(argumentTypes[j], paramArrayType))
                            break;
                    }
                    else
                    {
                        //if (argumentTypes[j] == typeof(object))
                        //    continue;

                        if (!TypeUtils.CanAssign(argumentTypes[j], paramArrayType))
                        {
                            if (argumentTypes[j].IsCOMObject)
                                // ReSharper disable once PossibleMistakenSystemTypeArgument
                                if (paramArrayType.IsInstanceOfType(argumentTypes[j]))
                                    continue;

                            break;
                        }
                    }
                }
            }

            if (j == argumentTypes.Length)
            {
                // This is a valid routine so we move it up the candidates list
                parameterArrayTypes[currentIndex] = paramArrayType;
                candidates[currentIndex++] = candidates[i];
            }
        }

        // If we didn't find a method
        if (currentIndex == 0)
            return null;

        if (currentIndex == 1)
            return candidates[0];

        currentIndex = RemoveMethodsOfBaseTypes(candidates, parameterArrayTypes, currentIndex);

        // As in C#, the method to invoke must be more specific than every other candidate.
        // Such a method wins each comparison, so the walk below always ends on it. A candidate
        // that ties with the current winner does not stop the walk, since a later candidate
        // can be more specific than both.
        var min = 0;
        var ambiguous = false;

        for (var i = 1; i < currentIndex; i++)
        {
            var newMin = FindMostSpecificMethod(
                candidates[min],
                parameterArrayTypes[min],
                candidates[i],
                parameterArrayTypes[i],
                argumentTypes);

            if (newMin == 0)
            {
                ambiguous = true;
            }
            else if (newMin == 2)
            {
                min = i;
                ambiguous = false;
            }
        }

        // The candidates before the winner may not have been compared with it,
        // so check that the winner is also more specific than each of them.
        for (var i = 0; i < min && !ambiguous; i++)
        {
            var result = FindMostSpecificMethod(
                candidates[min],
                parameterArrayTypes[min],
                candidates[i],
                parameterArrayTypes[i],
                argumentTypes);

            ambiguous = result != 1;
        }

        if (!ambiguous)
            return candidates[min];

        ambiguousMethods = candidates
            .Take(currentIndex)
            .Where((_, i) => !IsWorseThanAnother(i))
            .ToArray();

        return null;

        bool IsWorseThanAnother(int index)
        {
            for (var i = 0; i < currentIndex; i++)
            {
                if (i == index)
                    continue;

                var result = FindMostSpecificMethod(
                    candidates[index],
                    parameterArrayTypes[index],
                    candidates[i],
                    parameterArrayTypes[i],
                    argumentTypes);

                if (result == 2)
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Removes the candidates declared in a base type of the type that declares another candidate.
    /// </summary>
    /// <param name="candidates">The applicable candidate methods.</param>
    /// <param name="parameterArrayTypes">The element types of the parameter arrays of the candidates.</param>
    /// <param name="count">The number of candidates.</param>
    /// <returns>
    /// The number of remaining candidates, which are moved to the start of both arrays.
    /// </returns>
    private static int RemoveMethodsOfBaseTypes(MethodBase[] candidates, Type?[] parameterArrayTypes, int count)
    {
        // As in C#, only the methods of the most derived types remain, even if a removed method
        // matches the arguments better.
        var declaringTypes = new Type[count];
        for (var i = 0; i < count; i++)
            declaringTypes[i] = GetIntroducingType(candidates[i]);

        var remaining = 0;
        for (var i = 0; i < count; i++)
        {
            if (IsHidden(declaringTypes[i], declaringTypes))
                continue;

            candidates[remaining] = candidates[i];
            parameterArrayTypes[remaining] = parameterArrayTypes[i];
            remaining++;
        }

        return remaining;

        static bool IsHidden(Type type, Type[] declaringTypes)
        {
            foreach (var other in declaringTypes)
                if (HidesMethodsOf(other, type))
                    return true;

            return false;
        }

        static bool HidesMethodsOf(Type other, Type type)
        {
            // As in C#, a method of a class other than Object also removes the methods declared
            // in interfaces, although an interface is not a base type of a class.
            return type.IsBaseTypeOf(other)
                || type.IsInterface && other.IsClass && other != typeof(object);
        }
    }

    /// <summary>
    /// Returns the type that introduced the specified method.
    /// </summary>
    /// <param name="method">The method to get the introducing type for.</param>
    /// <returns>
    /// The type that declares the method or, for an override, the type that declares
    /// the overridden method.
    /// </returns>
    private static Type GetIntroducingType(MethodBase method)
    {
        if (method is MethodInfo mi)
        {
            var definition = mi.GetBaseDefinition();

            // A covariant return override occupies a new slot, so GetBaseDefinition returns
            // the override itself. The compiler marks such an override with PreserveBaseOverridesAttribute.
            if (definition.IsDefined(typeof(PreserveBaseOverridesAttribute), inherit: false)
                && FindOverriddenMethod(definition) is { } overridden)
                return GetIntroducingType(overridden);

            method = definition;
        }

        Debug.Assert(method.DeclaringType is not null);
        return method.DeclaringType;

        static MethodInfo? FindOverriddenMethod(MethodInfo method)
        {
            // An override overrides the nearest virtual method with the same parameter types.
            var parameters = method.GetParameters();

            for (var type = method.DeclaringType!.BaseType; type is not null; type = type.BaseType)
            {
                var overridden = type
                    .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.IsVirtual && m.Name == method.Name && HasSameParameterTypes(m.GetParameters(), parameters));

                if (overridden is not null)
                    return overridden;
            }

            return null;
        }
    }

    private static int FindMostSpecific(
        ParameterInfo[] p1, Type? paramArrayType1,
        ParameterInfo[] p2, Type? paramArrayType2,
        Type[] types)
    {
        // A method using params is always less specific than one not using params
        if (paramArrayType1 is not null && paramArrayType2 is null)
            return 2;

        if (paramArrayType1 is null && paramArrayType2 is not null)
            return 1;

        // now either p1 and p2 both use params or neither does.

        var p1Less = false;
        var p2Less = false;

        for (var i = 0; i < types.Length; i++)
        {
            // If a param array is present, then either
            //     the user re-ordered the parameters in which case
            //         the argument to the param array is either an array
            //             in which case the params is conceptually ignored and so paramArrayType1 is null
            //         or the argument to the param array is a single element
            //             in which case paramOrder[i] == p1.Length - 1 for that element
            //     or the user did not re-order the parameters in which case
            //         the paramOrder array could contain indexes larger than p.Length - 1 (see VSW 577286)
            //         so any index >= p.Length - 1 is being put in the param array

            var c1 = paramArrayType1 is not null && i >= p1.Length - 1
                ? paramArrayType1
                : p1[i].ParameterType;

            var c2 = paramArrayType2 is not null && i >= p2.Length - 1
                ? paramArrayType2
                : p2[i].ParameterType;

            if (c1 == c2)
                continue;

            switch (FindMostSpecificType(c1, c2, types[i]))
            {
                case 0: return 0;
                case 1: p1Less = true; break;
                case 2: p2Less = true; break;
            }
        }

        // Two way p1Less and p2Less can be equal. All the arguments are the
        // same they both equal false, otherwise there were things that both
        // were the most specific type on....
        if (p1Less == p2Less)
        {
            if (!p1Less)
            {
                var usesDefaults1 = UsesDefaultArguments(p1, paramArrayType1, types.Length);
                var usesDefaults2 = UsesDefaultArguments(p2, paramArrayType2, types.Length);

                // As in C#, a method whose parameters all get arguments is better than a method
                // that needs default arguments, and methods that both need them are ambiguous.
                if (usesDefaults1 != usesDefaults2)
                    return usesDefaults1 ? 2 : 1;

                // Methods without default arguments differ in length only in their expanded form,
                // and the one with more declared parameters is better.
                if (!usesDefaults1)
                {
                    if (p1.Length > p2.Length)
                        return 1;

                    if (p2.Length > p1.Length)
                        return 2;
                }
            }

            return 0;
        }

        return p1Less ? 1 : 2;

        static bool UsesDefaultArguments(ParameterInfo[] parameters, Type? paramArrayType, int argumentCount)
        {
            // In the expanded form, the parameter array takes the remaining arguments, possibly none.
            var count = paramArrayType is not null
                ? parameters.Length - 1
                : parameters.Length;

            return count > argumentCount;
        }
    }

    private static int FindMostSpecificType(Type c1, Type c2, Type t)
    {
        // If the two types are exact move on...
        if (c1 == c2)
            return 0;

        if (c1 == t)
            return 1;

        if (c2 == t)
            return 2;

        if (c1.IsByRef || c2.IsByRef)
        {
            if (c1.IsByRef && c2.IsByRef)
            {
                c1 = c1.GetElementType()!;
                c2 = c2.GetElementType()!;
            }
            else if (c1.IsByRef)
            {
                if (c1.GetElementType() == c2)
                    return 2;

                c1 = c1.GetElementType()!;
            }
            else
            {
                if (c2.GetElementType() == c1)
                    return 1;

                c2 = c2.GetElementType()!;
            }
        }

        bool c1FromC2;
        bool c2FromC1;

        // ReSharper disable once ConditionIsAlwaysTrueOrFalse
        Debug.Assert(c1 is not null);

        // ReSharper disable once ConditionIsAlwaysTrueOrFalse
        Debug.Assert(c2 is not null);

        if (c1.IsPrimitive && c2.IsPrimitive)
        {
            c1FromC2 = TypeUtils.CanConvertPrimitive(c2, c1);
            c2FromC1 = TypeUtils.CanConvertPrimitive(c1, c2);
        }
        else
        {
            c1FromC2 = TypeUtils.CanAssign(c2, c1);
            c2FromC1 = TypeUtils.CanAssign(c1, c2);
        }

        if (c1FromC2 == c2FromC1)
            return 0;

        if (c1FromC2)
            return 2;

        return 1;
    }

    private static int FindMostSpecificMethod(
        MethodBase m1, Type? paramArrayType1,
        MethodBase m2, Type? paramArrayType2,
        Type[] types)
    {
        var p1 = m1.GetParameters();
        var p2 = m2.GetParameters();

        var result = FindMostSpecific(p1, paramArrayType1, p2, paramArrayType2, types);
        if (result != 0)
            return result;

        // Reflection lists a covariant return override along with the method it overrides.
        // Both belong to the type that introduced the method, so neither removes the other,
        // and the override is chosen for its more specific return type.
        if (HasSameParameterTypes(p1, p2))
        {
            Debug.Assert(m1.DeclaringType is not null);
            Debug.Assert(m2.DeclaringType is not null);

            if (m1.DeclaringType.IsSubclassOf(m2.DeclaringType))
                return 1;

            if (m2.DeclaringType.IsSubclassOf(m1.DeclaringType))
                return 2;
        }

        return 0;
    }

    private static bool HasSameParameterTypes(ParameterInfo[] p1, ParameterInfo[] p2)
    {
        if (p1.Length != p2.Length)
            return false;

        for (var i = 0; i < p1.Length; i++)
            if (p1[i].ParameterType != p2[i].ParameterType)
                return false;

        return true;
    }
}
