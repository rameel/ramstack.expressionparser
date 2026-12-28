using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

using Ramstack.Parsing.Expressions;

namespace Ramstack.Parsing;

[TestFixture]
public class ExpressionParserTest
{
    private static List<object[]> ExpressionSource =>
        GetResource("Expressions.txt");

    private static List<object[]> StringConcatSource =>
        GetResource("StringConcat.txt");

    private static List<object[]> ErrorsSource =>
        GetResource("Errors.txt");

    private static List<object[]> EvaluatesSource
    {
        get
        {
            var list = new List<object[]>();
            list.Add(["""version.parse("1.2.3.4")""", Version.Parse("1.2.3.4")]);
            list.Add(["""Math.Max(1d, 15)""", 15d]);
            list.Add(["""sbyte.MinValue""", sbyte.MinValue]);
            list.Add(["""-0x80000000""", int.MinValue]);
            list.Add(["""- 2147483648""", int.MinValue]);
            list.Add([""" 0x80000000""", 0x80000000]);
            list.Add(["""-0x8000000000000000""", long.MinValue]);
            list.Add(["""-9223372036854775808L""", long.MinValue]);
            list.Add([""" 0x8000000000000000""", 0x8000000000000000L]);
            list.Add(["""ulong.MaxValue""", ulong.MaxValue]);
            list.Add(["""Guid.Empty""", Guid.Empty]);
            list.Add(["""1 :> DayOfWeek :> object""", DayOfWeek.Monday]);
            list.Add(["""(DayOfWeek.Friday :> object).ToString()""", "Friday"]);
            list.Add(["""-(DayOfWeek.Friday :> int)""", -5]);
            return list;
        }
    }

    private static IEnumerable<TestCaseData> DeepExpressionSource
    {
        get
        {
            const int Count = 200_000;

            yield return Case("prefix operators", new string('-', Count) + "1");
            yield return Case("casts", "1" + Repeat(":>int", Count));
            yield return Case("binary operators", string.Join(" + ", Enumerable.Repeat("1", Count)));
            yield return Case("null-coalescing operators", string.Join(" ?? ", Enumerable.Repeat("\"a\"", Count)));
            yield return Case("member access", "\"a\"" + Repeat(".Length.ToString()", Count));
            yield return Case("indexers", "\"a\"" + Repeat("[0].ToString()", Count));
            yield return Case("calls", "\"a\"" + Repeat("()", Count));
            yield return Case("calls on a member", "\"a\".ToString" + Repeat("()", Count));

            static TestCaseData Case(string name, string expression) =>
                new TestCaseData(expression).SetArgDisplayNames(name);

            static string Repeat(string value, int count) =>
                string.Concat(Enumerable.Repeat(value, count));
        }
    }

    private static IEnumerable<TestCaseData> DeepNestingSource
    {
        get
        {
            const int Count = 200_000;

            foreach (var stackSize in new[] { 256 * 1024, 1024 * 1024 })
            {
                yield return Case("parentheses", new string('(', Count) + "1" + new string(')', Count), stackSize);
                yield return Case("arguments", Repeat("f(", Count) + "1" + Repeat(")", Count), stackSize);
                yield return Case("indexers", Repeat("x[", Count) + "1" + Repeat("]", Count), stackSize);
                yield return Case("conditional true branches", Repeat("1 > 0 ? ", Count) + "1" + Repeat(" : 1", Count), stackSize);
                yield return Case("conditional false branches", Repeat("1 > 0 ? 1 : ", Count) + "1", stackSize);
            }

            static TestCaseData Case(string name, string expression, int stackSize) =>
                new TestCaseData(expression, stackSize).SetArgDisplayNames(name, $"{stackSize / 1024} KB");

            static string Repeat(string value, int count) =>
                string.Concat(Enumerable.Repeat(value, count));
        }
    }

    private static IEnumerable<TestCaseData> StackBudgetSource
    {
        get
        {
            yield return Case("prefix operators", new string('-', 255) + "1");
            yield return Case("casts", "1" + Repeat(":>int", 255));
            yield return Case("binary operators", string.Join(" + ", Enumerable.Repeat("1", 256)));
            yield return Case("null-coalescing operators", string.Join(" ?? ", Enumerable.Repeat("\"a\"", 256)));
            yield return Case("indexers and calls", "\"abc\"" + Repeat("[0].ToString()", 85));
            yield return Case("conditional operators", Repeat("1 > 0 ? 1 : ", 254) + "1");
            yield return Case("parentheses", new string('(', 150) + "1" + new string(')', 150));

            static TestCaseData Case(string name, string expression) =>
                new TestCaseData(expression).SetArgDisplayNames(name);

            static string Repeat(string value, int count) =>
                string.Concat(Enumerable.Repeat(value, count));
        }
    }

    private static IEnumerable<TestCaseData> LiftedBinaryOperatorSource
    {
        get
        {
            yield return Case("NullableInt + 1", typeof(int?), 6);
            yield return Case("NullInt + 1", typeof(int?), null);
            yield return Case("NullableInt + 1L", typeof(long?), 6L);
            yield return Case("NullableInt + Big", typeof(long?), 15L);
            yield return Case("NullableInt * 2.5", typeof(double?), 12.5);
            yield return Case("NullableInt / 2", typeof(int?), 2);
            yield return Case("NullableInt % 2", typeof(int?), 1);
            yield return Case("NullableInt - NullableLong", typeof(long?), -2L);
            yield return Case("NullableByte + NullableByte", typeof(int?), 6);
            yield return Case("NullableChar + 1", typeof(int?), 98);
            yield return Case("NullableDecimal + 1", typeof(decimal?), 3.5m);
            yield return Case("NullableUInt + NullableInt", typeof(long?), 9L);
            yield return Case("NullableULong + 1u", typeof(ulong?), 9UL);
            yield return Case("NullInt + null", typeof(int?), null);
            yield return Case("Count + null", typeof(int?), null);
            yield return Case("null % Big", typeof(long?), null);

            yield return Case("NullableInt & 1", typeof(int?), 1);
            yield return Case("NullableInt | NullableLong", typeof(long?), 7L);
            yield return Case("NullableInt ^ 1", typeof(int?), 4);
            yield return Case("NullableTrue & true", typeof(bool?), true);
            yield return Case("NullBool & false", typeof(bool?), false);
            yield return Case("NullBool | true", typeof(bool?), true);
            yield return Case("NullBool ^ true", typeof(bool?), null);
            yield return Case("Flag & null", typeof(bool?), null);
            yield return Case("Flag | null", typeof(bool?), true);

            yield return Case("NullableInt << 1", typeof(int?), 10);
            yield return Case("NullableByte << 1", typeof(int?), 6);
            yield return Case("1 << NullableInt", typeof(int?), 32);
            yield return Case("NullableLong << NullableInt", typeof(long?), 224L);
            yield return Case("-NullableInt >>> 28", typeof(int?), 15);
            yield return Case("-NullableLong >>> 60", typeof(long?), 15L);
            yield return Case("NullInt << 1", typeof(int?), null);
            yield return Case("Count << null", typeof(int?), null);
            yield return Case("null >> Count", typeof(int?), null);
            yield return Case("Big << null", typeof(long?), null);
            yield return Case("NullableLong << null", typeof(long?), null);

            yield return Case("NullableDay | DayOfWeek.Monday", typeof(DayOfWeek?), DayOfWeek.Friday);
            yield return Case("NullableDay & Day", typeof(DayOfWeek?), DayOfWeek.Monday);
            yield return Case("NullableDay + 1", typeof(DayOfWeek?), DayOfWeek.Saturday);
            yield return Case("NullDay | Day", typeof(DayOfWeek?), null);
            yield return Case("Day | null", typeof(DayOfWeek?), null);

            yield return Case("NullableDate - Date", typeof(TimeSpan?), TimeSpan.FromDays(1));
            yield return Case("Date + NullableSpan", typeof(DateTime?), new DateTime(2020, 1, 1, 1, 0, 0));
            yield return Case("Date + null", typeof(DateTime?), null);
            yield return Case("NullableDate + null", typeof(DateTime?), null);
            yield return Case("null - Date", typeof(TimeSpan?), null);
            yield return Case("null - NullableDate", typeof(TimeSpan?), null);
            yield return Case("Span * null", typeof(TimeSpan?), null);
            yield return Case("null * Span", typeof(TimeSpan?), null);

            static TestCaseData Case(string expression, Type type, object? expected) =>
                new(expression, type, expected);
        }
    }

    private static IEnumerable<TestCaseData> NullLiteralOppositeStructSource
    {
        get
        {
            // For an operand of the struct type, the operator whose parameter is of that type is better than a lifted one,
            // so the operator with a parameter of a reference type receives the null literal.
            yield return Case("Label + null", typeof(Label), new Label("a<null>"));
            yield return Case("NullableLabel + null", typeof(Label?), null);

            // Operators declared with nullable parameters receive the null literal.
            yield return Case("NullableTally + null", typeof(Tally?), new Tally(2));
            yield return Case("null + NullableTally", typeof(Tally?), new Tally(2));
            yield return Case("Gauge + null", typeof(Gauge?), new Gauge(-1));

            // The conversion of the null literal to double? is better than to Complex?, and to long? is better
            // than to BigInteger? or ulong?. TimeSpan * double is the only operator with TimeSpan on the left.
            yield return Case("NullableComplex + null", typeof(Complex?), null);
            yield return Case("NullableSpan * null", typeof(TimeSpan?), null);
            yield return Case("NullableBigInteger < null", typeof(bool), false);

            // C# applies the operator with the parameters Marker and Marker? in its normal form, and for the operator
            // with the parameters Stamp? and StampNote?, converts the operand to Stamp?.
            yield return Case("Marker == null", typeof(bool), true);
            yield return Case("Marker != null", typeof(bool), false);
            yield return Case("Stamp + null", typeof(Stamp), new Stamp(1));
            yield return Case("null + Stamp", typeof(Stamp), new Stamp(1));

            // The null literal has no type, so C# applies the lifted operator of Score, not the operator of Bonus
            // with the parameters Score? and Bonus?.
            yield return Case("Score + null", typeof(Score?), null);
            yield return Case("null + Score", typeof(Score?), null);
            yield return Case("NullableScore + null", typeof(Score?), null);

            // The null literal converts to a struct through a user-defined implicit conversion from a reference
            // or nullable type, so C# applies the operator in its normal form rather than the lifted one. Of
            // the conversions from int? and long?, C# applies the one from int?, since int? converts to long?.
            // An operand of type Tag? does not convert to Tag, so C# applies the lifted operator to it.
            yield return Case("Segment == null", typeof(bool), true);
            yield return Case("null != Segment", typeof(bool), false);
            yield return Case("Tag + null", typeof(Tag), new Tag("a<null>"));
            yield return Case("null + Tag", typeof(Tag), new Tag("<null>a"));
            yield return Case("NullableTag + null", typeof(Tag?), null);
            yield return Case("Grade + null", typeof(Grade), new Grade(0));

            // The conversion of the null literal to Pin is ambiguous, but the conversion to string is better,
            // so C# applies the operator with the parameter of type string.
            yield return Case("Pin - null", typeof(Pin), new Pin(2));

            // An operator declared in a struct can take the operand of the struct type as a parameter of another type.
            // C# boxes the operand, or converts it through a user-defined implicit conversion declared in the struct
            // or in the parameter type, and for the lifted form, converts the result to its nullable form. Rank
            // implements IFormattable, which is a better conversion target than object.
            yield return Case("Box + null", typeof(Box), new Box(1));
            yield return Case("null + Box", typeof(Box), new Box(-1));
            yield return Case("NullableBox + null", typeof(Box), new Box(1));
            yield return Case("Rank + null", typeof(Rank), new Rank(1));
            yield return Case("NullableRank + null", typeof(Rank), new Rank(1));
            yield return Case("Route + null", typeof(Route?), null);
            yield return Case("NullableRoute + null", typeof(Route?), null);
            yield return Case("Width + null", typeof(Width), new Width(10));
            yield return Case("Height + null", typeof(Height), new Height(10));

            static TestCaseData Case(string expression, Type type, object? expected) =>
                new(expression, type, expected);
        }
    }

    private static IEnumerable<TestCaseData> NullLiteralOppositeValueTypeSource
    {
        get
        {
            // C# warns that the result of these expressions is always the same, but compiles them.
            #pragma warning disable CS0458, CS0464, CS0472, CS8073
            yield return Case("Count == null", c => c.Count == null);
            yield return Case("null != Count", c => null != c.Count);
            yield return Case("Count > null", c => c.Count > null);
            yield return Case("Count + null", c => c.Count + null);
            yield return Case("Day == null", c => c.Day == null);
            yield return Case("Day | null", c => c.Day | null);
            yield return Case("Date == null", c => c.Date == null);
            yield return Case("Date + null", c => c.Date + null);
            yield return Case("null - Date", c => null - c.Date);
            yield return Case("NullableDate + null", c => c.NullableDate + null);
            yield return Case("Ratio == null", c => c.Ratio == null);
            yield return Case("NullablePair == null", c => c.NullablePair == null);
            yield return Case("null != NullPair", c => null != c.NullPair);
            yield return Case("NullableByte + null", c => c.NullableByte + null);
            yield return Case("Span * null", c => c.Span * null);
            yield return Case("NullableComplex + null", c => c.NullableComplex + null);
            yield return Case("NullableBigInteger < null", c => c.NullableBigInteger < null);
            yield return Case("NullableTally + null", c => c.NullableTally + null);
            yield return Case("Gauge + null", c => c.Gauge + null);
            yield return Case("Label + null", c => c.Label + null);
            yield return Case("NullableLabel + null", c => c.NullableLabel + null);
            yield return Case("Chain + null", c => c.Chain + null);
            yield return Case("Score + null", c => c.Score + null);
            yield return Case("null + NullableScore", c => null + c.NullableScore);
            yield return Case("Marker == null", c => c.Marker == null);
            yield return Case("Marker + null", c => c.Marker + null);
            yield return Case("null + Marker", c => null + c.Marker);
            yield return Case("Stamp + null", c => c.Stamp + null);
            yield return Case("null + Stamp", c => null + c.Stamp);

            // A user-defined implicit conversion makes the conversion of the null literal to one parameter type better
            // than to the other: Pass? converts to PassText, Draft converts to Document through the operator of its
            // base class Paper, and Celsius? converts to Kelvin?.
            yield return Case("NullablePass + null", c => c.NullablePass + null);
            yield return Case("Folder + null", c => c.Folder + null);
            yield return Case("Thermometer + null", c => c.Thermometer + null);

            // The null literal converts to a struct through a user-defined implicit conversion. The conversion
            // operator of ArraySegment<T> takes a non-nullable array, hence the null-forgiving operator.
            yield return Case("Segment == null", c => c.Segment == null!);
            yield return Case("null != Segment", c => null! != c.Segment);
            yield return Case("Tag + null", c => c.Tag + null);
            yield return Case("null + Tag", c => null + c.Tag);
            yield return Case("NullableTag + null", c => c.NullableTag + null);
            yield return Case("Grade + null", c => c.Grade + null);
            yield return Case("Pin - null", c => c.Pin - null);

            // The operand of a struct type is converted to a parameter of another type.
            yield return Case("Box + null", c => c.Box + null);
            yield return Case("null + Box", c => null + c.Box);
            yield return Case("NullableBox + null", c => c.NullableBox + null);
            yield return Case("Rank + null", c => c.Rank + null);
            yield return Case("NullableRank + null", c => c.NullableRank + null);
            yield return Case("Route + null", c => c.Route + null);
            yield return Case("NullableRoute + null", c => c.NullableRoute + null);
            yield return Case("Width + null", c => c.Width + null);
            yield return Case("Height + null", c => c.Height + null);
            #pragma warning restore CS0458, CS0464, CS0472, CS8073

            static TestCaseData Case<T>(string expression, Expression<Func<NullableContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    private static IEnumerable<TestCaseData> NullLiteralOppositeClassSource
    {
        get
        {
            // The null literal converts to the parameter of the user-defined operator, and an operand of a derived class
            // is passed without a conversion node. The conversion of the literal to string is better than to object.
            yield return Case("Title + null", c => c.Title + null);
            yield return Case("Subtitle + null", c => c.Subtitle + null);
            yield return Case("null + Greeting", c => null + c.Greeting);
            yield return Case("Holder + null", c => c.Holder + null);
            yield return Case("Note + null", c => c.Note + null);
            yield return Case("Memo + null", c => c.Memo + null);

            // The operators of a base class are candidates only if the derived class declares no applicable operator.
            yield return Case("Overlay + null", c => c.Overlay + null);
            yield return Case("Appeal == null", c => c.Appeal == null);

            // C# applies a user-defined equality operator rather than comparing references.
            yield return Case("Verdict == null", c => c.Verdict == null);
            yield return Case("null != Verdict", c => null != c.Verdict);
            yield return Case("Name == null", c => c.Name == null);
            yield return Case("null != Name", c => null != c.Name);
            yield return Case("Release == null", c => c.Release == null);
            yield return Case("Callback == null", c => c.Callback == null);

            // Without an applicable user-defined operator, references are compared. C# applies the predefined equality
            // operators of a delegate type rather than the operators of MulticastDelegate, and the C# compiler ignores
            // these operators for an operand of type MulticastDelegate as well.
            yield return Case("Obj == null", c => c.Obj == null);
            yield return Case("null != Comparable", c => null != c.Comparable);
            yield return Case("Handler == null", c => c.Handler == null);
            yield return Case("null != Handler", c => null != c.Handler);
            yield return Case("Multicast == null", c => c.Multicast == null);

            static TestCaseData Case<T>(string expression, Expression<Func<ClassOperatorContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    private static IEnumerable<TestCaseData> DelegateOperatorSource
    {
        get
        {
            // C# applies the equality operators of Delegate and builds combination and removal with Delegate.Combine
            // and Delegate.Remove, whose result is converted to the delegate type.
            yield return Case("First == Second", c => c.First == c.Second);
            yield return Case("First != Other", c => c.First != c.Other);
            yield return Case("First + Second", c => c.First + c.Second);
            yield return Case("First - Other", c => c.First - c.Other);
            yield return Case("First + Other - First", c => c.First + c.Other - c.First);

            // The null literal takes the delegate type. C# compares a delegate with the null literal by reference.
            yield return Case("First + null", c => c.First + null);
            yield return Case("null - First", c => null - c.First);
            yield return Case("First == null", c => c.First == null);
            yield return Case("null != First", c => null != c.First);

            // An operand that converts to the delegate type of the other operand by variance is passed as is.
            yield return Case("ObjectFactory == StringFactory", c => c.ObjectFactory == c.StringFactory);
            yield return Case("StringFactory + ObjectFactory", c => c.StringFactory + c.ObjectFactory);
            yield return Case("ObjectFactory - StringFactory", c => c.ObjectFactory - c.StringFactory);

            static TestCaseData Case<T>(string expression, Expression<Func<DelegateOperatorContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    private static IEnumerable<TestCaseData> InParameterSource
    {
        get
        {
            // As in C#, an argument for an 'in' parameter is passed without a modifier and converts to the type
            // of the parameter as an argument for a value parameter does.
            yield return Case("Describe(Ticket)", c => InParameterContext.Describe(c.Ticket));
            yield return Case("Widen(Count)", c => InParameterContext.Widen(c.Count));
            yield return Case("Widen(Small)", c => InParameterContext.Widen(c.Small));
            yield return Case("Wrap(Count)", c => InParameterContext.Wrap(c.Count));
            yield return Case("Box(Name)", c => InParameterContext.Box(c.Name));
            yield return Case("Box(Count)", c => InParameterContext.Box(c.Count));
            yield return Case("Pick(Count)", c => InParameterContext.Pick(c.Count));
            yield return Case("Indexer[Small]", c => c.Indexer[c.Small]);
            yield return Case("Ticket + Name", c => c.Ticket + c.Name);

            static TestCaseData Case<T>(string expression, Expression<Func<InParameterContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    private static IEnumerable<TestCaseData> InParameterOperatorSource
    {
        get
        {
            // As in C#, a user-defined operator or conversion with 'in' parameters applies as the same operator
            // with parameters passed by value does.
            yield return Case("Rating - Rival", c => c.Rating - c.Rival);
            yield return Case("Rating == Rival", c => c.Rating == c.Rival);
            yield return Case("Rating != Rival", c => c.Rating != c.Rival);
            yield return Case("Rating < Rival", c => c.Rating < c.Rival);
            yield return Case("NullableRating - Rating", c => c.NullableRating - c.Rating);
            yield return Case("NullableRating == Rating", c => c.NullableRating == c.Rating);
            yield return Case("Scale * Count", c => c.Scale * c.Count);
            yield return Case("-Rating", c => -c.Rating);
            yield return Case("!Rating", c => !c.Rating);
            yield return Case("-NullableRating", c => -c.NullableRating);
            yield return Case("!NullableRating", c => !c.NullableRating);
            #pragma warning disable CS8073
            yield return Case("Rating == null", c => c.Rating == null);
            #pragma warning restore CS8073
            yield return Case("Remark + null", c => c.Remark + null);
            yield return Case("(Rating :> long)", c => (long)c.Rating);
            yield return Case("(Rating :> int)", c => (int)c.Rating);
            yield return Case("Switch && true", c => c.Switch && true);
            yield return Case("Switch ? 1 : 0", c => c.Switch ? 1 : 0);

            static TestCaseData Case<T>(string expression, Expression<Func<InOperatorContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    private static IEnumerable<TestCaseData> NullCoalescingOnReferenceTypeSource
    {
        get
        {
            // a converts to B
            yield return Case("Name ?? Obj", c => c.Name ?? c.Obj);
            yield return Case("Circle ?? Shape", c => c.Circle ?? c.Shape);
            yield return Case("Name ?? Comparable", c => c.Name ?? c.Comparable);
            yield return Case("Text ?? Name", c => c.Text ?? c.Name);
            yield return Case("Number ?? Count", c => c.Number ?? c.Count);
            yield return Case("Comparable ?? Obj", c => c.Comparable ?? c.Obj);
            yield return Case("Chars ?? Enumerable", c => c.Chars ?? c.Enumerable);

            // b converts to A
            yield return Case("Obj ?? Name", c => c.Obj ?? c.Name);
            yield return Case("Shape ?? Circle", c => c.Shape ?? c.Circle);
            yield return Case("Obj ?? Count", c => c.Obj ?? c.Count);
            yield return Case("Obj ?? NullableInt", c => c.Obj ?? c.NullableInt);
            yield return Case("Comparable ?? Count", c => c.Comparable ?? c.Count);
            yield return Case("Name ?? Text", c => c.Name ?? c.Text);
            yield return Case("Obj ?? Comparable", c => c.Obj ?? c.Comparable);
            yield return Case("Enumerable ?? Chars", c => c.Enumerable ?? c.Chars);
            yield return Case("Name ?? null", c => c.Name ?? null);

            static TestCaseData Case<T>(string expression, Expression<Func<ReferenceConversionContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    private static IEnumerable<TestCaseData> StringAdditionWithUserDefinedOperatorSource
    {
        get
        {
            yield return Case("Title + Name", c => c.Title + c.Name);
            yield return Case("Title + NullName", c => c.Title + c.NullName);
            yield return Case("Title + Name + \"x\"", c => c.Title + c.Name + "x");
            yield return Case("Subtitle + Name", c => c.Subtitle + c.Name);
            yield return Case("Name + Greeting", c => c.Name + c.Greeting);
            yield return Case("Holder + Name", c => c.Holder + c.Name);
            yield return Case("Badge + Name", c => c.Badge + c.Name);
            yield return Case("Note + Name", c => c.Note + c.Name);
            yield return Case("Memo + Name", c => c.Memo + c.Name);

            static TestCaseData Case<T>(string expression, Expression<Func<StringAdditionContext, T>> expected) =>
                new TestCaseData(expression, expected).SetArgDisplayNames(expression);
        }
    }

    [OneTimeSetUp]
    public void Setup()
    {
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    [Test]
    public void ContextTest()
    {
        var parameter = Expression.Parameter(typeof(UserInfo), "u");
        var binder = new ContextAwareBinder(parameter);

        var result = ExpressionParser.Parse("name != lastName && name.Length > 0", binder);
        Assert.That(result.ToString(), Is.EqualTo("((u.Name != u.LastName) AndAlso (u.Name.Length > 0))"));
    }

    [TestCaseSource(nameof(EvaluatesSource))]
    public void EvaluateExpression(string expression, object result) =>
        Assert.That(ExpressionParser.Evaluate(expression), Is.TypeOf(result.GetType()).And.EqualTo(result));

    [Test]
    public void Evaluate_DateTimeToday_ReturnsCurrentDate()
    {
        // The date can change during evaluation, so the result is compared with the dates before and after it.
        var before = DateTime.Today;
        var result = ExpressionParser.Evaluate("DateTime.Today");
        var after = DateTime.Today;

        Assert.That(result, Is.EqualTo(before).Or.EqualTo(after));
    }

    [Test]
    public void Evaluate_ContextOfDerivedType_BindsMembersOfDeclaredType()
    {
        var context = new ValueContext();

        Assert.That(ExpressionParser.Evaluate<IValueContext, int>("Value", context), Is.EqualTo(1));
        Assert.That(ExpressionParser.Evaluate<object, string>("ToString()", context), Is.EqualTo(context.ToString()));
    }

    [Test]
    public void Evaluate_MemberOfRuntimeContextTypeOnly_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            ExpressionParser.Evaluate<IValueContext, int>("Extra", new ValueContext()));

        Assert.That(exception!.Message, Is.EqualTo("Cannot resolve symbol 'Extra'."));
    }

    [TestCase("List.Count", 3)]
    [TestCase("List.Contains(2)", true)]
    [TestCase("List.GetEnumerator().MoveNext()", true)]
    [TestCase("List.GetHashCode() == List.GetHashCode()", true)]
    [TestCase("ReadOnly.Count", 3)]
    [TestCase("Derived[1]", "item 1")]
    [TestCase("Derived.Describe()", "InterfaceImplementation.Describe")]
    [TestCase("Derived.ToString()", "InterfaceImplementation")]
    [TestCase("Derived.Equals(Derived)", true)]
    public void Evaluate_MemberOfBaseInterfaceOrObject_BindsMember(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new InterfaceContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [TestCase("Derived.Value", "IDerivedInterface.Value")]
    [TestCase("Derived.Name()", "IDerivedInterface.Name")]
    public void Evaluate_MemberHiddenByDerivedInterface_BindsMemberOfDerivedInterface(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new InterfaceContext()), Is.EqualTo(expected));

    [TestCase("Derived.Field", 2)]
    [TestCase("Derived.Property", "derived")]
    public void Evaluate_MemberHiddenByDerivedClass_BindsMemberOfDerivedClass(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new { Derived = new DerivedMembers() }), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [Test]
    public void Evaluate_UnqualifiedMemberInDerivedContext_BindsMemberOfDerivedClass() =>
        Assert.That(ExpressionParser.Evaluate("Field", new DerivedMembers()), Is.TypeOf<int>().And.EqualTo(2));

    [TestCase("DerivedMembers.InheritedField", 3)]
    [TestCase("DerivedMembers.InheritedProperty", 4)]
    [TestCase("DerivedMembers.InheritedMethod()", 5)]
    [TestCase("DerivedMembers.ImportedMember", 2)]
    public void Parse_QualifiedStaticMemberOfDerivedClass_BindsMember(string expression, int expected)
    {
        var binder = new DefaultBinder();
        binder.RegisterType(typeof(DerivedMembers));

        var result = ExpressionParser.Parse(expression, binder);
        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var value = Expression.Lambda<Func<int>>(result.Value!).Compile()();
        Assert.That(value, Is.EqualTo(expected));
    }

    [TestCase("InheritedField", "symbol 'InheritedField'")]
    [TestCase("InheritedProperty", "symbol 'InheritedProperty'")]
    [TestCase("InheritedMethod()", "method 'InheritedMethod()'")]
    public void Parse_InheritedStaticMemberOfImportedClass_ReturnsError(string expression, string unresolved)
    {
        var binder = new DefaultBinder();
        binder.RegisterType(typeof(DerivedMembers), importAsStatic: true);

        var result = ExpressionParser.Parse(expression, binder);

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Cannot resolve {unresolved}."));
    }

    [Test]
    public void Parse_SameMemberImportedFromBaseAndDerivedTypes_ReturnsAmbiguityError()
    {
        var binder = new DefaultBinder();
        binder.RegisterType(typeof(BaseMembers), importAsStatic: true);
        binder.RegisterType(typeof(DerivedMembers), importAsStatic: true);

        var result = ExpressionParser.Parse("ImportedMember", binder);

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found")
            .And.Contain(nameof(BaseMembers)).And.Contain(nameof(DerivedMembers)));
    }

    [TestCase("IDerivedInterface.Create()", "IBaseInterface.Create")]
    [TestCase("IDerivedInterface.ReferenceEquals(Derived, Derived)", true)]
    public void Evaluate_StaticMemberOfBaseInterfaceOrObject_BindsMember(string expression, object expected)
    {
        var parameter = Expression.Parameter(typeof(InterfaceContext), "c");
        var binder = new ContextAwareBinder(parameter);
        binder.RegisterType(typeof(IDerivedInterface));

        var result = ExpressionParser.Parse(expression, binder);
        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var body = Expression.Convert(result.Value!, typeof(object));
        var value = Expression.Lambda<Func<InterfaceContext, object>>(body, parameter).Compile()(new InterfaceContext());
        Assert.That(value, Is.TypeOf(expected.GetType()).And.EqualTo(expected));
    }

    [Test]
    public void Evaluate_InterfaceContext_BindsMembersOfBaseInterfacesAndObject()
    {
        IList<int> list = [1, 2, 3];

        Assert.That(ExpressionParser.Evaluate<IList<int>, int>("Count", list), Is.EqualTo(3));
        Assert.That(ExpressionParser.Evaluate<IList<int>, bool>("Contains(2)", list), Is.True);
        Assert.That(ExpressionParser.Evaluate<IList<int>, string>("ToString()", list), Is.EqualTo(list.ToString()));
    }

    [TestCase("Derived.Pick(1)", "DerivedOverloads.Pick(long)")]
    [TestCase("Derived.Overridden(1)", "DerivedOverloads.Overridden(long)")]
    [TestCase("Derived.Optional()", "DerivedOverloads.Optional(int)")]
    [TestCase("Derived[1]", "DerivedOverloads.this[long]")]
    public void Evaluate_ApplicableMethodOfDerivedClass_HidesMethodsOfBaseClass(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new { Derived = new DerivedOverloads() }), Is.EqualTo(expected));

    [Test]
    public void Evaluate_NoApplicableMethodOfDerivedClass_BindsMethodOfBaseClass() =>
        Assert.That(ExpressionParser.Evaluate("Derived.Pick(\"x\")", new { Derived = new DerivedOverloads() }), Is.EqualTo("BaseOverloads.Pick(string)"));

    [TestCase("Covariant(1)", "BaseOverloads.Covariant(int)")]
    [TestCase("Covariant(1L)", "DerivedOverloads.Covariant(long)")]
    public void Parse_CovariantReturnOverride_BindsAsOverrideOfBaseClassMethod(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(DerivedOverloads), "d");

        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));
        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.Type, Is.EqualTo(typeof(string)));

        var value = Expression.Lambda<Func<DerivedOverloads, string>>(result.Value!, parameter).Compile()(new DerivedOverloads());
        Assert.That(value, Is.EqualTo(expected));
    }

    [Test]
    public void Evaluate_ApplicableMethodOfDerivedInterface_HidesMethodsOfBaseInterface() =>
        Assert.That(ExpressionParser.Evaluate("Derived.Pick(1)", new InterfaceContext()), Is.EqualTo("IDerivedInterface.Pick(long)"));

    [Test]
    public void Evaluate_MethodsOfVariantBaseInterfaces_DoNotHideEachOther() =>
        Assert.That(ExpressionParser.Evaluate("Consumers.Pick(\"x\")", new InterfaceContext()), Is.EqualTo("IConsumer<string>.Pick(string)"));

    [Test]
    public void Parse_ApplicableStaticMethodOfDerivedClass_HidesMethodsOfBaseClass()
    {
        var binder = new DefaultBinder();
        binder.RegisterType(typeof(DerivedOverloads));

        var result = ExpressionParser.Parse("DerivedOverloads.Create(1)", binder);
        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var value = Expression.Lambda<Func<string>>(result.Value!).Compile()();
        Assert.That(value, Is.EqualTo("DerivedOverloads.Create(long)"));
    }

    [TestCase(typeof(BaseOverloads), typeof(DerivedOverloads), "DerivedOverloads.Create(long)")]
    [TestCase(typeof(IStaticOverloads), typeof(ClassOverloads), "ClassOverloads.Create(long)")]
    [TestCase(typeof(IStaticOverloads), typeof(StructOverloads), "IStaticOverloads.Create(int)")]
    public void Parse_StaticMethodsImportedFromSeveralTypes_ChoosesFromMostDerivedTypes(Type first, Type second, string expected)
    {
        var binder = new DefaultBinder();
        binder.RegisterType(first, importAsStatic: true);
        binder.RegisterType(second, importAsStatic: true);

        var result = ExpressionParser.Parse("Create(1)", binder);
        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var value = Expression.Lambda<Func<string>>(result.Value!).Compile()();
        Assert.That(value, Is.EqualTo(expected));
    }

    [Test]
    public void Parse_SameStaticMethodImportedFromUnrelatedTypes_ReturnsAmbiguityError()
    {
        var binder = new DefaultBinder();
        binder.RegisterType(typeof(BaseOverloads), importAsStatic: true);
        binder.RegisterType(typeof(UnrelatedOverloads), importAsStatic: true);

        var result = ExpressionParser.Parse("Create(1)", binder);

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found")
            .And.Contain(nameof(BaseOverloads)).And.Contain(nameof(UnrelatedOverloads)));
    }

    [TestCase("Both.Count")]
    [TestCase("Both[0]")]
    public void Parse_MemberOfUnrelatedBaseInterfaces_ReturnsAmbiguityError(string expression)
    {
        var parameter = Expression.Parameter(typeof(InterfaceContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found"));
    }

    [Test]
    public void Parse_MemberOfVariantBaseInterfaces_ReturnsAmbiguityError()
    {
        var parameter = Expression.Parameter(typeof(InterfaceContext), "c");
        var result = ExpressionParser.Parse("Producers.Value", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found"));
    }

    [TestCaseSource(nameof(InconvertibleResultSource))]
    public void Evaluate_ResultNotConvertibleToResultType_ThrowsArgumentException(Func<object?> evaluate, string expected)
    {
        var exception = Assert.Throws<ArgumentException>(() => evaluate());

        Assert.That(exception!.Message, Is.EqualTo(expected));
    }

    private static IEnumerable<TestCaseData> InconvertibleResultSource
    {
        get
        {
            const string VoidCall = "TimeZoneInfo.ClearCachedData()";
            var context = new ValueContext();

            yield return Case("Evaluate, void",
                () => ExpressionParser.Evaluate(VoidCall),
                "Cannot convert type 'System.Void' to 'System.Object'.");

            yield return Case("Evaluate with context, void",
                () => ExpressionParser.Evaluate(VoidCall, context),
                "Cannot convert type 'System.Void' to 'System.Object'.");

            yield return Case("Evaluate<TResult>, void",
                () => ExpressionParser.Evaluate<int>(VoidCall),
                "Cannot convert type 'System.Void' to 'System.Int32'.");

            yield return Case("Evaluate<TResult>, no conversion",
                () => ExpressionParser.Evaluate<string>("1"),
                "Cannot convert type 'System.Int32' to 'System.String'.");

            yield return Case("Evaluate<TContext, TResult>, void",
                () => ExpressionParser.Evaluate<IValueContext, object>(VoidCall, context),
                "Cannot convert type 'System.Void' to 'System.Object'.");

            yield return Case("Evaluate<TContext, TResult>, no conversion",
                () => ExpressionParser.Evaluate<IValueContext, string>("Value", context),
                "Cannot convert type 'System.Int32' to 'System.String'.");

            static TestCaseData Case(string name, Func<object?> evaluate, string expected) =>
                new TestCaseData(evaluate, expected).SetArgDisplayNames(name);
        }
    }

    [TestCase("-1u", -1L)]
    [TestCase("-4294967295u", -4294967295L)]
    [TestCase("-3000000000", -3000000000L)]
    [TestCase("-(5 :> uint)", -5L)]
    [TestCase("-(2147483648)", -2147483648L)]
    [TestCase("-(0x80000000)", -2147483648L)]
    [TestCase("-2147483648u", -2147483648L)]
    [TestCase("-0x80000000u", -2147483648L)]
    [TestCase("-(2147483648) - 1", -2147483649L)]
    public void Evaluate_NegatedUInt32_ReturnsNegatedInt64(string expression, long expected) =>
        Assert.That(ExpressionParser.Evaluate(expression), Is.TypeOf<long>().And.EqualTo(expected));

    [TestCase("0x1d", 29)]
    [TestCase("0x1F", 31)]
    [TestCase("0b1L", 1L)]
    [TestCase("0b1u", 1u)]
    [TestCase("0xFFul", 255ul)]
    public void Evaluate_HexadecimalOrBinaryLiteral_ReturnsInteger(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [TestCaseSource(nameof(RealLiteralSource))]
    public void Evaluate_RealLiteral_ReturnsValueOfLiteralType(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    private static IEnumerable<TestCaseData> RealLiteralSource
    {
        get
        {
            // The integer part does not fit in ulong.
            yield return new("100000000000000000000.0", 1e20);
            yield return new("100000000000000000000e0", 1e20);
            yield return new("100000000000000000000d", 1e20);
            yield return new("100000000000000000000f", 1e20f);
            yield return new("100000000000000000000m", 100000000000000000000m);
            yield return new("79228162514264337593543950335m", decimal.MaxValue);
            yield return new("18446744073709551616.5", 18446744073709551616.5);

            // As in C#, a value too small for the type becomes zero.
            yield return new("1e-400", 0d);
            yield return new("1e-50f", 0f);
            yield return new("1e-100m", 0m);
        }
    }

    [TestCase("-'a'", -97)]
    [TestCase("+'a'", 97)]
    [TestCase("~'a'", -98)]
    [TestCase("'a' << 1", 194)]
    [TestCase("'a' >> 1", 48)]
    [TestCase("'a' >>> 1", 48)]
    [TestCase("1 << 'a'", 2)]
    public void Evaluate_CharOperand_PromotesToInt32(string expression, int expected) =>
        Assert.That(ExpressionParser.Evaluate(expression), Is.TypeOf<int>().And.EqualTo(expected));

    [TestCase("Sum(Numbers)", 6)]
    [TestCase("Count(Words)", 2)]
    [TestCase("IsWords(Words)", true)]
    [TestCase("""string.Join(",", Words)""", "a,b")]
    [TestCase("string.Concat(Objects)", "x1")]
    [TestCase("""string.Concat(Objects) + "!" """, "x1!")]
    public void Evaluate_ArrayForParamArray_PassesArray(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new ParamArrayContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [TestCase("Sum(1, 2, 3)", 6)]
    [TestCase("Sum(5)", 5)]
    [TestCase("Count(Numbers)", 1)]
    [TestCase("Count(Words, Words)", 2)]
    [TestCase("""string.Join(",", "a", "b")""", "a,b")]
    [TestCase("Sum()", 0)]
    [TestCase("Count()", 0)]
    public void Evaluate_ElementsForParamArray_CreatesArray(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new ParamArrayContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [TestCase("Doubler(2)", 4)]
    [TestCase("Doubler.Invoke(2)", 4)]
    [TestCase("Doubler.ToString()", "System.Func`2[System.Int32,System.Int32]")]
    public void Evaluate_DelegateMember_CallsDelegateAndItsMethods(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new DelegateContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    // As in C#, an argument converts implicitly to the parameter of the delegate, including an integer constant
    // within the range of the parameter type, the null literal, and a user-defined implicit conversion.
    [TestCase("Doubler('a')", 194)]
    [TestCase("Halver(3)", "1.5")]
    [TestCase("Negator(1)", -1L)]
    [TestCase("Small(255)", 255)]
    [TestCase("Offset(-128)", -128)]
    [TestCase("Huge(5000000000L)", 5000000000UL)]
    [TestCase("Day(0)", "Sunday")]
    [TestCase("""Describe("a")""", "a")]
    [TestCase("Describe(null)", "<null>")]
    [TestCase("Length(null)", -1)]
    [TestCase("Optional(null)", -1)]
    public void Evaluate_DelegateArgumentWithImplicitConversion_CallsDelegate(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new DelegateContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    // As in C#, the null literal alone is passed as the parameter array itself.
    [TestCase("""Join("a", "b")""", "a,b")]
    [TestCase("Join()", "")]
    [TestCase("Join(Words)", "x,y")]
    [TestCase("Join(null)", "<null array>")]
    [TestCase("""Join("a", null)""", "a,<null>")]
    [TestCase("Scale(3)", 6)]
    [TestCase("Scale(3, 10)", 30)]
    public void Evaluate_DelegateWithParamArrayOrOptionalParameter_CallsDelegate(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new DelegateContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [TestCase("Doubler(1.9)", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    [TestCase("Doubler(4000000000L)", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    [TestCase("Doubler(1, 2, 3)", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    [TestCase("Doubler()", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    [TestCase("""Doubler("s")""", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    [TestCase("Doubler(null)", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    [TestCase("Small(300)", "Delegate 'System.Func`2[System.Byte,System.Int32]' has some invalid arguments.")]
    [TestCase("Small(-1)", "Delegate 'System.Func`2[System.Byte,System.Int32]' has some invalid arguments.")]
    [TestCase("Day(1)", "Delegate 'System.Func`2[System.DayOfWeek,System.String]' has some invalid arguments.")]
    [TestCase("GetFunc()(1.9)", "Delegate 'System.Func`2[System.Int32,System.Int32]' has some invalid arguments.")]
    public void Parse_DelegateWithInvalidArguments_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(DelegateContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
        Assert.That(result.Exception, Is.Null);
    }

    // Delegate and MulticastDelegate have no Invoke method, so a member of these types cannot be invoked, as in C#.
    [TestCase("Untyped()", "Non-invocable member 'Untyped' cannot be used like a method.")]
    [TestCase("Multicast()", "Non-invocable member 'Multicast' cannot be used like a method.")]
    [TestCase("Self.Untyped()", "Non-invocable member 'Untyped' cannot be used like a method.")]
    public void Parse_DelegateWithoutInvokeMethod_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(DelegateContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
        Assert.That(result.Exception, Is.Null);
    }

    // As in C#, any expression of a delegate type can be invoked. Unlike C#, where '(F)(1)' is parsed as a cast,
    // a delegate in parentheses is invoked too, because a cast is written with ':>'.
    [TestCase("GetFunc()(1)", 3)]
    [TestCase("Self.GetFunc()(1)", 3)]
    [TestCase("GetStaticFunc()(1)", 4)]
    [TestCase("Factory()(1)", 5)]
    [TestCase("Funcs[0](1)", 101)]
    [TestCase("FuncList[0](1)", 201)]
    [TestCase("(Flag ? Doubler : GetFunc())(1)", 2)]
    [TestCase("(Missing ?? Doubler)(1)", 2)]
    [TestCase("(Doubler)(1)", 2)]
    [TestCase("((Doubler))(1)", 2)]
    [TestCase("(Self.Doubler)(1)", 2)]
    [TestCase("GetFunc()('a')", 99)]
    public void Evaluate_DelegateExpression_CallsDelegate(string expression, int expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new DelegateContext()), Is.EqualTo(expected));

    [TestCase("Doubler(1)(2)", "Method name expected (expression: Doubler(1)).")]
    [TestCase("GetUntyped()()", "Method name expected (expression: GetUntyped()).")]
    [TestCase("(GetFunc)(1)", "Cannot resolve symbol 'GetFunc'.")]
    public void Parse_CallOfNonDelegateExpression_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(DelegateContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
        Assert.That(result.Exception, Is.Null);
    }

    [TestCase("StaticDelegates.Tripler(2)")]
    [TestCase("StaticDelegates.Tripler.Invoke(2)")]
    [TestCase("StaticDelegates.GetTripler()(2)")]
    public void Evaluate_StaticDelegateMemberOfType_CallsDelegate(string expression)
    {
        var binder = new DefaultBinder();
        binder.RegisterType(typeof(StaticDelegates));

        var result = ExpressionParser.Parse(expression, binder);
        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var value = Expression.Lambda<Func<int>>(result.Value!).Compile()();
        Assert.That(value, Is.EqualTo(6));
    }

    [TestCase("Missing ?? StringOnly", "string")]
    [TestCase("Missing ?? StringAndBool", "string")]
    [TestCase("""Flag ? StringOnly : "x" """, "string")]
    [TestCase("StringAndBool && Flag", true)]
    public void Evaluate_UserDefinedImplicitConversion_UsesOperatorForTargetType(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new ConversionContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [Test]
    public void Parse_NoUserDefinedImplicitConversionToTargetType_ReturnsError()
    {
        var parameter = Expression.Parameter(typeof(ConversionContext), "c");
        var result = ExpressionParser.Parse("Missing ?? BoolOnly", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(
            $"Operator '??' cannot be applied to operands of type 'System.String' and '{typeof(ConvertibleToBool)}'."));
    }

    [TestCase("Defaults()", "1 Monday True null")]
    [TestCase("""Defaults(5, DayOfWeek.Friday, Guid.NewGuid(), "a")""", "5 Friday False a")]
    [TestCase("Mixed(1)", "1 2 0")]
    [TestCase("Mixed(1, 3)", "1 3 0")]
    [TestCase("Mixed(1, 3, 4, 5)", "1 3 2")]
    [TestCase("WithMissing()", "Missing 0")]
    [TestCase("""string.Format("x")""", "x")]
    [TestCase(""" "a,b".Split(",").Length """, 2)]
    [TestCase(""" "a,b".Split(',').Length """, 2)]
    public void Evaluate_OmittedOptionalArguments_UsesDefaultValues(string expression, object expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new OptionalContext()), Is.TypeOf(expected.GetType()).And.EqualTo(expected));

    [TestCase("Numbers.Length", 3)]
    [TestCase("Matrix.Length", 6)]
    [TestCase("Cube.Length", 8)]
    [TestCase("Jagged.Length", 2)]
    [TestCase("Jagged[1].Length", 3)]
    [TestCase("Untyped.Length", 2)]
    public void Evaluate_ArrayLength_ReturnsNumberOfElements(string expression, int expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new ArrayContext()), Is.TypeOf<int>().And.EqualTo(expected));

    // As in C#, an index converts to the first of int, uint, long, and ulong to which it converts implicitly.
    [TestCase("Numbers[1]", 2)]
    [TestCase("Numbers[ByteIndex]", 2)]
    [TestCase("Numbers[1u]", 2)]
    [TestCase("Numbers[1L]", 2)]
    [TestCase("Numbers[1UL]", 2)]
    [TestCase("Numbers[LongIndex]", 2)]
    [TestCase("Numbers[ToLongIndex]", 2)]
    [TestCase("Numbers[ToUIntIndex]", 2)]
    [TestCase("Numbers[ToIntAndLongIndex]", 2)]
    [TestCase("Numbers[ToUIntAndLongIndex]", 2)]
    [TestCase("Matrix[1L, 2u]", 6)]
    [TestCase("Jagged[1L][2UL]", 3)]
    public void Evaluate_ArrayIndexOfIntegerType_ReturnsElement(string expression, int expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new ArrayContext()), Is.TypeOf<int>().And.EqualTo(expected));

    // As in C#, an index of type uint, long, or ulong is converted to int with an overflow check.
    [TestCase("Numbers[4294967295u]")]
    [TestCase("Numbers[4294967296L]")]
    [TestCase("Numbers[18446744073709551615UL]")]
    public void Evaluate_ArrayIndexOutOfInt32Range_ThrowsOverflowException(string expression) =>
        Assert.That(() => ExpressionParser.Evaluate(expression, new ArrayContext()), Throws.TypeOf<OverflowException>());

    [TestCase("Numbers[1.0]", "Cannot implicitly convert type 'System.Double' to 'System.Int32'.")]
    [TestCase("Numbers[1m]", "Cannot implicitly convert type 'System.Decimal' to 'System.Int32'.")]
    [TestCase("Numbers[NullableIndex]", "Cannot implicitly convert type 'System.Nullable`1[System.Int32]' to 'System.Int32'.")]
    public void Parse_ArrayIndexOfNonIntegerType_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(ArrayContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
        Assert.That(result.Exception, Is.Null);
    }

    [TestCase("!Flag", false)]
    [TestCase("!NullableFlag", true)]
    [TestCase("!WithLogicalNot", true)]
    [TestCase("!WithInheritedLogicalNot", true)]
    [TestCase("!NullableWithLogicalNot", true)]
    public void LogicalNotTest(string expression, bool expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new LogicalNotContext()), Is.EqualTo(expected));

    [Test]
    public void LogicalNotOnOnesComplementOnlyTest()
    {
        var parameter = Expression.Parameter(typeof(LogicalNotContext), "c");
        var result = ExpressionParser.Parse("!WithOnesComplement", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(
            $"Unary operator '!' cannot be applied to operand of type '{typeof(OnesComplementOperand)}'."));
    }

    [TestCase("Pick(97 :> byte)", "int")]
    [TestCase("Pick('a')", "char")]
    public void Evaluate_ByteArgument_DoesNotSelectCharOverload(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new OverloadContext()), Is.EqualTo(expected));

    [TestCase("WithDefault(1)", "(int)")]
    [TestCase("WithDefault(1, 2)", "(int, int = 0)")]
    [TestCase("ParamsOrDefault(1)", "(int, int = 0)")]
    [TestCase("Expanded(1, 2, 3)", "(int, int, params int[])")]
    [TestCase("ExpandedOrDefault(1)", "(int, params int[])")]
    public void Evaluate_OmittedOptionalArguments_SelectsOverloadAsCSharp(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new OverloadContext()), Is.EqualTo(expected));

    [TestCase("BothDefaults(1)")]
    [TestCase("ExpandedBothDefaults(1)")]
    public void Parse_OverloadsWithDefaultArguments_ReturnsAmbiguityError(string expression)
    {
        var parameter = Expression.Parameter(typeof(OverloadContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found"));
    }

    [TestCase("Later(Words)", "string[]")]
    [TestCase("string.Concat(Words)", "ab")]
    public void Evaluate_AmbiguousPairBeforeBestOverload_SelectsBestOverload(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new OverloadContext()), Is.EqualTo(expected));

    [Test]
    public void Parse_NoOverloadBetterThanAllOthers_ReturnsAmbiguityError()
    {
        var parameter = Expression.Parameter(typeof(OverloadContext), "c");
        var result = ExpressionParser.Parse("""NoBest("a", "b")""", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found"));
    }

    [TestCase("Total(1)", "1")]
    [TestCase("Total(Count)", "3")]
    [TestCase("Total(Limit)", "5")]
    [TestCase("Total(NoLimit)", "null")]
    [TestCase("Average(Limit)", "5")]
    [TestCase("Price(Count)", "3")]
    [TestCase("Price(Limit)", "5")]
    [TestCase("TotalIn(Limit)", "5")]
    [TestCase("Sum(Count, Limit, NoLimit)", "3, 5, null")]
    [TestCase("Self[Limit]", "[5]")]
    public void Evaluate_ArgumentOfOtherNumericTypeForNullableParameter_ConvertsArgument(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new NullableParameterContext()), Is.EqualTo(expected));

    [TestCase("Pick(Count)", "long?")]
    [TestCase("Pick(Limit)", "long?")]
    [TestCase("LongOrObject(Count)", "long?")]
    [TestCase("LongOrUInt(Port)", "long")]
    [TestCase("LongOrULong(Port)", "long")]
    [TestCase("TwoParameters(Count, Count)", "(int?, long)")]
    public void Evaluate_OverloadsWithNullableParameters_SelectsOverloadAsCSharp(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new NullableParameterContext()), Is.EqualTo(expected));

    [Test]
    public void Parse_OverloadsWithUnrelatedNullableParameter_ReturnsAmbiguityError()
    {
        var parameter = Expression.Parameter(typeof(NullableParameterContext), "c");
        var result = ExpressionParser.Parse("DoubleOrLong(Count)", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found"));
    }

    [TestCase("Total(1.5)", "Total(System.Double)")]
    [TestCase("NotNullable(Limit)", "NotNullable(System.Nullable`1[System.Int32])")]
    [TestCase("OnDay(Count)", "OnDay(System.Int32)")]
    public void Parse_ArgumentWithoutConversionToNullableParameter_ReturnsError(string expression, string method)
    {
        var parameter = Expression.Parameter(typeof(NullableParameterContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Cannot resolve method '{method}'."));
    }

    [TestCase("Abs(-1)", typeof(int), 1)]
    [TestCase("Abs(\"x\")", typeof(string), "context.Abs(string)")]
    [TestCase("Trim(1)", typeof(string), "Trim(int)")]
    [TestCase("Trim(\"x\")", typeof(string), "context.Trim(string)")]
    public void Evaluate_NoApplicableContextMethod_BindsStaticMethod(string expression, Type type, object expected) =>
        AssertResult(new FallbackContext(), expression, type, expected);

    [TestCase("Trim(1.5)", "Trim(System.Double)")]
    [TestCase("Length(1)", "Length(System.Int32)")]
    [TestCase("Length()", "Length()")]
    [TestCase("Self.Length(1, \"x\")", "Length(System.Int32, System.String)")]
    [TestCase("Self.Abs(-1)", "Abs(System.Int32)")]
    public void Parse_NoApplicableMethod_ReturnsError(string expression, string method)
    {
        var parameter = Expression.Parameter(typeof(FallbackContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Cannot resolve method '{method}'."));
        Assert.That(result.Exception, Is.Null);
    }

    // Both overloads of the context are applicable, so the call does not fall back to Math.Pow.
    [Test]
    public void Parse_AmbiguousContextMethod_ReturnsAmbiguityError()
    {
        var parameter = Expression.Parameter(typeof(FallbackContext), "c");
        var result = ExpressionParser.Parse("Pow(2.0, 3.0)", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found").And.Contain(nameof(FallbackContext)));
    }

    // Neither an overload that does not accept the arguments nor one that is worse than another overload is listed.
    [TestCase("Choose(\"x\", \"y\")", "Choose(System.String, System.Object)", "Choose(System.IComparable, System.String)")]
    [TestCase("Choices[\"x\", \"y\"]", "Item [System.String, System.Object]", "Item [System.IComparable, System.String]")]
    [TestCase("abs(-1.5f)", "Abs(Single) (in System.Math)", "Abs(Single) (in System.MathF)")]
    public void Parse_AmbiguousCall_ListsOnlyAmbiguousCandidates(string expression, string first, string second)
    {
        var parameter = Expression.Parameter(typeof(AmbiguousContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);

        var lines = result.ErrorMessage!.Split("\r\n    ");
        Assert.That(lines[0], Is.EqualTo("Ambiguous match found:"));
        Assert.That(lines, Has.Length.EqualTo(3));
        Assert.That(lines[1..], Has.One.Contains(first).And.One.Contains(second));
    }

    [Test]
    public void BindToMethod_NoApplicableMethod_ReturnsNull()
    {
        var binder = new DefaultBinder();

        Assert.That(binder.BindToMethod(typeof(string), new Identifier("Substring"), [typeof(string)], isStatic: false), Is.Null);
        Assert.That(binder.BindToMethod(null, new Identifier("Abs"), [typeof(string)], isStatic: true), Is.Null);
    }

    [Test]
    public void Parse_ByteArgumentForCharParameter_ReturnsError()
    {
        var parameter = Expression.Parameter(typeof(OverloadContext), "c");
        var result = ExpressionParser.Parse("OnlyChar(97 :> byte)", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public void Evaluate_TypeWithWriteOnlyProperties_UsesReadableIndexer() =>
        Assert.That(ExpressionParser.Evaluate("Mixed[1]", new IndexerContext()), Is.EqualTo("item 1"));

    [Test]
    public void Parse_TypeWithWriteOnlyIndexer_ReturnsNonIndexingError()
    {
        var parameter = Expression.Parameter(typeof(IndexerContext), "c");
        var result = ExpressionParser.Parse("WriteOnly[1]", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(
            $"Cannot apply indexing with [] to an expression of type '{typeof(WriteOnlyIndexer)}'."));
    }

    // As in C#, an indexer is accessed only with [], not by its name in metadata.
    [TestCase("Str.Chars", "Chars")]
    [TestCase("List.Item", "Item")]
    [TestCase("Map.Item", "Item")]
    [TestCase("Renamed.At", "At")]
    [TestCase("Mixed.Item", "Item")]
    [TestCase("WriteOnly.Item", "Item")]
    [TestCase("Self.Item", "Item")]
    [TestCase("Item", "Item")]
    public void Parse_IndexerAccessedByName_ReturnsError(string expression, string name)
    {
        var parameter = Expression.Parameter(typeof(IndexerContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Cannot resolve symbol '{name}'."));
        Assert.That(result.Exception, Is.Null);
    }

    [TestCase("Str.Chars(0)", "Chars(System.Int32)")]
    [TestCase("List.Item(0)", "Item(System.Int32)")]
    [TestCase("Item(0)", "Item(System.Int32)")]
    public void Parse_IndexerInvokedByName_ReturnsError(string expression, string method)
    {
        var parameter = Expression.Parameter(typeof(IndexerContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Cannot resolve method '{method}'."));
        Assert.That(result.Exception, Is.Null);
    }

    // As in C#, an indexer has no name in an expression, so it does not hide a property named like it.
    [TestCase("Derived.Item", "base item")]
    [TestCase("Renamed.Item", "renamed item")]
    public void Evaluate_PropertyNamedAsIndexer_ReturnsProperty(string expression, string expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new IndexerContext()), Is.EqualTo(expected));

    [TestCase("PrivateGetter", "AccessorContext.PrivateGetter")]
    [TestCase("ProtectedGetter", "AccessorContext.ProtectedGetter")]
    [TestCase("InternalGetter", "AccessorContext.InternalGetter")]
    [TestCase("Self.PrivateGetter", "AccessorContext.PrivateGetter")]
    [TestCase("PrivateGetter.Length", "AccessorContext.PrivateGetter")]
    [TestCase("StaticPrivateGetter", "AccessorContext.StaticPrivateGetter")]
    [TestCase("AccessorContext.StaticPrivateGetter", "AccessorContext.StaticPrivateGetter")]
    [TestCase("PrivateDelegate(1)", "AccessorContext.PrivateDelegate")]
    [TestCase("PrivateIndexer[1]", "PrivateGetterIndexer.this[System.Int32]")]
    [TestCase("Overloaded[1]", "OverloadedIndexer.this[System.Int32]")]
    public void Parse_NonPublicGetAccessor_ReturnsError(string expression, string property)
    {
        var parameter = Expression.Parameter(typeof(AccessorContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(
            $"The property or indexer '{typeof(ExpressionParserTest)}+{property}' "
            + "cannot be used in this context because the get accessor is inaccessible."));
    }

    [TestCase("WriteOnly")]
    [TestCase("WriteOnly.Length")]
    [TestCase("Self.WriteOnly")]
    public void Parse_PropertyWithoutGetAccessor_ReturnsError(string expression)
    {
        var parameter = Expression.Parameter(typeof(AccessorContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(
            $"The property or indexer '{typeof(AccessorContext)}.WriteOnly' cannot be used in this context because it lacks the get accessor."));
    }

    [Test]
    public void Evaluate_IndexerWithPublicGetAccessor_ReturnsValue() =>
        Assert.That(ExpressionParser.Evaluate("Overloaded[1L]", new AccessorContext()), Is.EqualTo("long 1"));

    [TestCase("NullInt ?? 1", typeof(int), 1)]
    [TestCase("NullableInt ?? 1", typeof(int), 5)]
    [TestCase("NullInt ?? NullableInt", typeof(int?), 5)]
    [TestCase("NullInt ?? 1L", typeof(long), 1L)]
    [TestCase("NullInt ?? 1.5", typeof(double), 1.5)]
    [TestCase("NullableByte ?? Count", typeof(int), 3)]
    [TestCase("NullInt ?? NullableLong", typeof(long?), 7L)]
    [TestCase("NullInt ?? (1 :> object)", typeof(object), 1)]
    [TestCase("NullInt ?? NullInt ?? 9", typeof(int), 9)]
    [TestCase("NullBool ?? Flag", typeof(bool), true)]
    [TestCase("NullDay ?? Day", typeof(DayOfWeek), DayOfWeek.Monday)]
    [TestCase("NullableDay ?? DayOfWeek.Sunday", typeof(DayOfWeek), DayOfWeek.Friday)]
    [TestCase("NullInt ?? null", typeof(int?), null)]
    [TestCase("null ?? NullableInt", typeof(int?), 5)]
    public void Evaluate_NullCoalescingOnNullable_ReturnsTypeOfCSharp(string expression, Type type, object? expected) =>
        AssertNullableResult(expression, type, expected);

    [TestCaseSource(nameof(NullCoalescingOnReferenceTypeSource))]
    public void Parse_NullCoalescingOnReferenceType_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));

        // The string form of the tree shows neither the conversion lambda nor the type of the result.
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    [TestCase("Name ?? Obj", typeof(object), "n")]
    [TestCase("NullName ?? Obj", typeof(object), "o")]
    [TestCase("NullObj ?? Count", typeof(object), 3)]
    [TestCase("NullObj ?? NullInt", typeof(object), null)]
    [TestCase("Text ?? Name", typeof(string), "text")]
    [TestCase("NullText ?? Name", typeof(string), "n")]
    [TestCase("NullNumber ?? Count", typeof(int), 3)]
    [TestCase("Name ?? NullName ?? Obj", typeof(object), "n")]
    [TestCase("NullName ?? null", typeof(string), null)]
    [TestCase("null ?? Name", typeof(string), "n")]
    [TestCase("null ?? NullName", typeof(string), null)]
    [TestCase("(null ?? Name).Length", typeof(int), 1)]
    [TestCase("null ?? null ?? Name", typeof(string), "n")]
    public void Evaluate_NullCoalescingOnReferenceType_ReturnsTypeOfCSharp(string expression, Type type, object? expected) =>
        AssertResult(new ReferenceConversionContext(), expression, type, expected);

    // C# rejects these expressions as well.
    [TestCase("Name ?? Count", "Operator '??' cannot be applied to operands of type 'System.String' and 'System.Int32'.")]
    [TestCase("Comparable ?? Convertible", "Operator '??' cannot be applied to operands of type 'System.IComparable' and 'System.IConvertible'.")]
    [TestCase("null ?? null", "Operator '??' cannot be applied to operands of type 'System.Object' and 'System.Object'.")]
    public void Parse_NullCoalescingWithoutResultType_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(ReferenceConversionContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(LiftedBinaryOperatorSource))]
    public void Evaluate_LiftedBinaryOperator_ReturnsNullableResult(string expression, Type type, object? expected) =>
        AssertNullableResult(expression, type, expected);

    [TestCase("NullableInt > 1", true)]
    [TestCase("NullInt > 1", false)]
    [TestCase("NullInt <= 1", false)]
    [TestCase("NullableInt >= NullableLong", false)]
    [TestCase("NullableInt < 1.5", false)]
    [TestCase("NullableInt == 5", true)]
    [TestCase("NullInt == 5", false)]
    [TestCase("NullInt != 5", true)]
    [TestCase("NullableInt == NullableLong", false)]
    [TestCase("NullableByte == 3", true)]
    [TestCase("NullableDecimal > 1", true)]
    [TestCase("NullableTrue == true", true)]
    [TestCase("NullBool == false", false)]
    [TestCase("NullableDay == DayOfWeek.Friday", true)]
    [TestCase("NullDay == DayOfWeek.Friday", false)]
    [TestCase("NullableDay > Day", true)]
    [TestCase("NullableDate > Date", true)]
    [TestCase("NullableDate == Date", false)]
    [TestCase("NullInt == null", true)]
    [TestCase("null != NullableInt", true)]
    [TestCase("NullDay == null", true)]
    [TestCase("NullableDay != null", true)]
    [TestCase("NullInt > null", false)]
    [TestCase("Count == null", false)]
    [TestCase("null == Count", false)]
    [TestCase("Count != null", true)]
    [TestCase("Count <= null", false)]
    [TestCase("Day == null", false)]
    [TestCase("Date == null", false)]
    [TestCase("null != Date", true)]
    [TestCase("Date > null", false)]
    [TestCase("NullableDate == null", false)]
    [TestCase("Ratio == null", false)]
    [TestCase("NullPair == null", true)]
    [TestCase("NullablePair != null", true)]
    [TestCase("NullableLanes == null", false)]
    [TestCase("null != NullableLanes", true)]
    [TestCase("NullLanes == null", true)]
    [TestCase("NullLanes != null", false)]
    public void Evaluate_LiftedComparison_ReturnsBoolean(string expression, bool expected) =>
        AssertNullableResult(expression, typeof(bool), expected);

    [TestCaseSource(nameof(NullLiteralOppositeValueTypeSource))]
    public void Parse_NullLiteralOppositeValueType_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        // As in C#, the operator is applied rather than replaced with its known result.
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));

        // The string form of the tree shows neither the type argument of Nullable`1 nor the operator method
        // and its lifted form.
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    [TestCaseSource(nameof(NullLiteralOppositeStructSource))]
    public void Evaluate_NullLiteralOppositeStruct_SelectsOperatorOfCSharp(string expression, Type type, object? expected) =>
        AssertNullableResult(expression, type, expected);

    [TestCaseSource(nameof(NullLiteralOppositeClassSource))]
    public void Parse_NullLiteralOppositeClass_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));

        // The string form of the tree shows neither the operator method nor the type of the null literal.
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    [TestCase("(Title + null).Text", typeof(string), "t")]
    [TestCase("(Subtitle + null).Text", typeof(string), "s")]
    [TestCase("(null + Greeting).Text", typeof(string), "g")]
    [TestCase("(Holder + null).Value", typeof(string), null)]
    [TestCase("(Note + null).Text", typeof(string), "o, string ")]
    [TestCase("(Memo + null).Text", typeof(string), "m")]
    [TestCase("Overlay + null", typeof(string), "Overlay: l")]
    [TestCase("Appeal == null", typeof(string), "a == null")]
    [TestCase("Verdict == null", typeof(string), "v == null")]
    [TestCase("null != Verdict", typeof(string), "null != v")]
    [TestCase("Handler == null", typeof(bool), false)]
    [TestCase("Multicast != null", typeof(bool), true)]
    public void Evaluate_NullLiteralOppositeClass_SelectsOperatorOfCSharp(string expression, Type type, object? expected) =>
        AssertResult(new ClassOperatorContext(), expression, type, expected);

    // C# rejects these expressions as well: Title declares no '-' operator, and neither conversion of the null literal
    // to the parameters of the '+' operators of Banner is better.
    [TestCase("Title - null", "Operator '-' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+Title' and 'System.Object'.")]
    [TestCase("Banner + null", "Ambiguous match found")]
    public void Parse_NullLiteralOppositeClassWithoutOperatorInCSharp_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(ClassOperatorContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith(expected));
    }

    // C# rejects these conversions as well: an array converts to an array of another element type only if both element
    // types are reference types, while the CLR also reads int[] as uint[] and DayOfWeek[] as int[].
    [TestCase("First(Numbers)", "Cannot resolve method 'First(System.Int32[])'.")]
    [TestCase("FirstOf(Numbers)", "Cannot resolve method 'FirstOf(System.Int32[])'.")]
    [TestCase("FirstInt(Days)", "Cannot resolve method 'FirstInt(System.DayOfWeek[])'.")]
    [TestCase("CountArrays(Numbers)", "Cannot resolve method 'CountArrays(System.Int32[])'.")]
    [TestCase("TakeJagged(Jagged)", "Cannot resolve method 'TakeJagged(System.Int32[][])'.")]
    [TestCase("TakeMatrix(Matrix)", "Cannot resolve method 'TakeMatrix(System.Int32[,])'.")]
    [TestCase("TakeSequence(Numbers)", "Cannot resolve method 'TakeSequence(System.Int32[])'.")]
    [TestCase("TakeList(Numbers)", "Cannot resolve method 'TakeList(System.Int32[])'.")]
    [TestCase("TakeReadOnlyList(Numbers)", "Cannot resolve method 'TakeReadOnlyList(System.Int32[])'.")]
    [TestCase("TakeArrays(Jagged)", "Cannot resolve method 'TakeArrays(System.Int32[][])'.")]
    [TestCase("TakeArrays(Batch)", "Cannot resolve method 'TakeArrays(Ramstack.Parsing.ExpressionParserTest+NumberBatch)'.")]
    [TestCase("TakeSequences(Jagged)", "Cannot resolve method 'TakeSequences(System.Int32[][])'.")]
    [TestCase("Reader[Numbers]", "Cannot resolve indexer 'Ramstack.Parsing.ExpressionParserTest+UnsignedReader.this[System.Int32[]]'.")]
    [TestCase("FirstFunc(Numbers)", "Delegate 'System.Func`2[System.UInt32[],System.UInt32]' has some invalid arguments.")]
    [TestCase("SumFunc(Numbers)", "Delegate 'System.Func`2[System.Collections.Generic.IEnumerable`1[System.UInt32],System.UInt32]' has some invalid arguments.")]
    [TestCase("Naturals ?? Numbers", "Operator '??' cannot be applied to operands of type 'System.UInt32[]' and 'System.Int32[]'.")]
    [TestCase("Naturals == Numbers", "Operator '==' cannot be applied to operands of type 'System.UInt32[]' and 'System.Int32[]'.")]
    [TestCase("Numbers != Days", "Operator '!=' cannot be applied to operands of type 'System.Int32[]' and 'System.DayOfWeek[]'.")]
    [TestCase("Flag ? Naturals : Numbers", "Operator '?:' cannot be applied to operands of type 'System.UInt32[]' and 'System.Int32[]'.")]
    [TestCase("Reader + Numbers", "Operator '+' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+UnsignedReader' and 'System.Int32[]'.")]
    [TestCase("Reader - Numbers", "Operator '-' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+UnsignedReader' and 'System.Int32[]'.")]
    public void Parse_ArrayOfOtherValueType_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(ArrayConversionContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
        Assert.That(result.Exception, Is.Null);
    }

    // C# rejects these conversions as well: a variant type argument converts by the same rules as an array element.
    [TestCase("TakeArrays(ArrayList)")]
    [TestCase("TakeArrays(ArraySequence)")]
    [TestCase("TakeFactory(Factory)")]
    [TestCase("TakeHandler(Handler)")]
    [TestCase("UnsignedArraySequence ?? ArraySequence")]
    [TestCase("NullBatch ?? UnsignedArraySequence")]
    [TestCase("Flag ? UnsignedArraySequence : ArrayList")]
    [TestCase("Flag ? UnsignedArraySequence : Batch")]
    [TestCase("UnsignedFactory == Factory")]
    [TestCase("UnsignedFactory != Factory")]
    [TestCase("UnsignedFactory + Factory")]
    [TestCase("UnsignedFactory - Factory")]
    public void Parse_VariantTypeOfArrayOfOtherValueType_ReturnsError(string expression)
    {
        var parameter = Expression.Parameter(typeof(ArrayConversionContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.Exception, Is.Null);
    }

    [TestCase("First(Naturals)", typeof(uint), 1u)]
    [TestCase("FirstOf(Naturals)", typeof(uint), 1u)]
    [TestCase("CountArrays(Naturals)", typeof(int), 1)]
    [TestCase("CountObjects(Words)", typeof(int), 2)]
    [TestCase("CountObjects(Numbers)", typeof(int), 1)]
    [TestCase("CountObjects(Jagged)", typeof(int), 2)]
    [TestCase("TakeObjects(Words)", typeof(string), "IEnumerable<object>")]
    [TestCase("TakeObjects(Jagged)", typeof(string), "IEnumerable<object>")]
    [TestCase("TakeObjectList(Words)", typeof(string), "IList<object>")]
    [TestCase("TakeObjectArrays(WordsList)", typeof(string), "IEnumerable<object[]>")]
    [TestCase("TakeObjectArrays(JaggedWords)", typeof(string), "IEnumerable<object[]>")]
    [TestCase("TakeNumberSequences(Jagged)", typeof(string), "IEnumerable<IEnumerable<int>>")]
    [TestCase("TakeNumberSequences(ArrayList)", typeof(string), "IEnumerable<IEnumerable<int>>")]
    [TestCase("TakeSequenceArray(Jagged)", typeof(string), "IEnumerable<int>[]")]
    [TestCase("TakeObjectFactory(WordsFactory)", typeof(string), "Func<object[]>")]
    [TestCase("TakeWordsHandler(ObjectsHandler)", typeof(string), "Action<string[]>")]
    [TestCase("TakeUntyped(Numbers)", typeof(string), "Array")]
    [TestCase("Reader[Naturals]", typeof(string), "[1]")]
    [TestCase("Reader + Naturals", typeof(string), "+1")]
    [TestCase("Reader - Naturals", typeof(string), "-1")]
    [TestCase("Reader * Words", typeof(string), "*a")]
    [TestCase("FirstFunc(Naturals)", typeof(uint), 1u)]
    [TestCase("Words == Objects", typeof(bool), false)]
    [TestCase("ArraySequence == ArrayList", typeof(bool), false)]
    public void Evaluate_ArrayOfReferenceTypeOrSameType_ConvertsAsCSharp(string expression, Type type, object expected) =>
        AssertResult(new ArrayConversionContext(), expression, type, expected);

    [TestCase("Choose(Numbers)", "object")]
    [TestCase("Choose(Naturals)", "uint[]")]
    [TestCase("ChooseArrays(ArrayList)", "IEnumerable<int[]>")]
    public void Evaluate_OverloadForArrayOfOtherValueType_SelectsOverloadOfCSharp(string expression, string expected) =>
        AssertResult(new ArrayConversionContext(), expression, typeof(string), expected);

    [TestCaseSource(nameof(DelegateOperatorSource))]
    public void Parse_DelegateOperator_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));

        // The string form of the tree shows neither the operator method nor the type of the null literal.
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    // Delegates are equal if they have the same run-time type and invocation list, even if they are different instances.
    [TestCase("First == Second", true)]
    [TestCase("First != Second", false)]
    [TestCase("First == Other", false)]
    [TestCase("First != Other", true)]
    [TestCase("ObjectFactory == StringFactory", true)]
    [TestCase("Missing == Missing", true)]
    [TestCase("First == Missing", false)]
    public void Evaluate_DelegateEquality_ComparesInvocationLists(string expression, bool expected) =>
        AssertResult(new DelegateOperatorContext(), expression, typeof(bool), expected);

    // The expected value lists the methods in the invocation list of the result, or is null if the result is null.
    [TestCase("First + Other", "Tick, Tock")]
    [TestCase("First + Second - First", "Tick")]
    [TestCase("First + Other - First", "Tock")]
    [TestCase("First - Second", null)]
    [TestCase("First + null", "Tick")]
    [TestCase("null + First", "Tick")]
    [TestCase("Missing + First", "Tick")]
    [TestCase("First - null", "Tick")]
    [TestCase("null - First", null)]
    [TestCase("StringFactory + ObjectFactory", "Create, Create")]
    public void Evaluate_DelegateCombinationOrRemoval_ReturnsDelegateOfCSharp(string expression, string? expected)
    {
        var parameter = Expression.Parameter(typeof(DelegateOperatorContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var value = Expression.Lambda<Func<DelegateOperatorContext, Delegate?>>(result.Value!, parameter).Compile()(new DelegateOperatorContext());
        var methods = value?.GetInvocationList().Select(d => d.Method.Name);

        Assert.That(methods is null ? null : string.Join(", ", methods), Is.EqualTo(expected));
    }

    // C# rejects these expressions as well: neither delegate type converts to the other, Delegate and MulticastDelegate
    // are not delegate types, so they have no '+' and '-' operators, and delegates have no relational operators.
    [TestCase("First == StringFactory", "Operator '==' cannot be applied to operands of type 'System.Action' and 'System.Func`1[System.String]'.")]
    [TestCase("First + StringFactory", "Operator '+' cannot be applied to operands of type 'System.Action' and 'System.Func`1[System.String]'.")]
    [TestCase("Untyped + First", "Operator '+' cannot be applied to operands of type 'System.Delegate' and 'System.Action'.")]
    [TestCase("Multicast - Multicast", "Operator '-' cannot be applied to operands of type 'System.MulticastDelegate' and 'System.MulticastDelegate'.")]
    [TestCase("First < Second", "Operator '<' cannot be applied to operands of type 'System.Action' and 'System.Action'.")]
    public void Parse_DelegateOperatorWithoutOperatorInCSharp_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(DelegateOperatorContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(InParameterSource))]
    public void Parse_InParameter_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    // As in C#, an argument for an 'in' or 'ref readonly' parameter is passed without a modifier,
    // and an omitted optional 'in' parameter gets its default value.
    [TestCase("Describe(Ticket)", typeof(string), "t")]
    [TestCase("Widen(5)", typeof(long), 5L)]
    [TestCase("Wrap(Count)", typeof(int?), 7)]
    [TestCase("Box(Count)", typeof(object), 7)]
    [TestCase("WithDefault()", typeof(int), 42)]
    [TestCase("WithDefault(1)", typeof(int), 1)]
    [TestCase("Quote(Ticket)", typeof(string), "'t'")]
    [TestCase("Pick(Count)", typeof(string), "in int")]
    [TestCase("PickByValue(Count)", typeof(string), "int")]
    [TestCase("Indexer[Count]", typeof(int), 70)]
    [TestCase("Doubler(Small)", typeof(int), 4)]
    [TestCase("Fallback(null)", typeof(int), -1)]
    [TestCase("(Ticket + Name).Code", typeof(string), "tn")]
    public void Evaluate_InParameter_PassesArgument(string expression, Type type, object? expected) =>
        AssertResult(new InParameterContext(), expression, type, expected);

    // As in C#, a method with a ref or out parameter is not applicable, since the argument has no modifier.
    [TestCase("Bump(Count)", "long")]
    [TestCase("Clear(Count)", "long")]
    public void Evaluate_OverloadWithRefOrOutParameter_SelectsOtherOverload(string expression, string expected) =>
        AssertResult(new InParameterContext(), expression, typeof(string), expected);

    // C# rejects these calls as well, since a ref or out parameter requires the modifier on the argument.
    [TestCase("OnlyRef(Count)", "OnlyRef(System.Int32)")]
    [TestCase("OnlyOut(Count)", "OnlyOut(System.Int32)")]
    public void Parse_RefOrOutParameter_ReturnsError(string expression, string method)
    {
        var parameter = Expression.Parameter(typeof(InParameterContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Cannot resolve method '{method}'."));
    }

    // C# rejects these invocations as well, since a ref or out parameter requires the modifier on the argument.
    [TestCase("Increment(Count)", typeof(RefFunc))]
    [TestCase("Reset(Count)", typeof(OutFunc))]
    public void Parse_DelegateWithRefOrOutParameter_ReturnsError(string expression, Type type)
    {
        var parameter = Expression.Parameter(typeof(InParameterContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Delegate '{type}' has some invalid arguments."));
    }

    [TestCaseSource(nameof(InParameterOperatorSource))]
    public void Parse_InParameterOperator_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    [TestCase("(Rating - Rival).Points", typeof(int), -2)]
    [TestCase("Rating == Rival", typeof(bool), false)]
    [TestCase("Rating != Rival", typeof(bool), true)]
    [TestCase("Rating < Rival", typeof(bool), true)]
    [TestCase("Rating > Rival", typeof(bool), false)]
    [TestCase("(NullableRating - Rating).Value.Points", typeof(int), 1)]
    [TestCase("NullableRating == Rating", typeof(bool), false)]
    [TestCase("(Scale * Count).Factor", typeof(int), 14)]
    [TestCase("(-Rating).Points", typeof(int), -3)]
    [TestCase("(~Rating).Points", typeof(int), -4)]
    [TestCase("!Rating", typeof(bool), false)]
    [TestCase("(-NullableRating).Value.Points", typeof(int), -4)]
    [TestCase("!NullableRating", typeof(bool?), false)]
    [TestCase("Rating == null", typeof(bool), false)]
    [TestCase("Rating != null", typeof(bool), true)]
    [TestCase("Remark + null", typeof(string), "l+null")]
    [TestCase("(Rating :> long)", typeof(long), 3L)]
    [TestCase("(Rating :> int)", typeof(int), 3)]
    [TestCase("Switch && true", typeof(bool), true)]
    [TestCase("Switch ? 1 : 0", typeof(int), 1)]
    [TestCase("Twice(Rating)", typeof(long), 6L)]
    public void Evaluate_InParameterOperator_AppliesOperator(string expression, Type type, object? expected) =>
        AssertResult(new InOperatorContext(), expression, type, expected);

    // As in C#, an operator with parameters passed by value is better than the same operator with 'in' parameters.
    [Test]
    public void Evaluate_OperatorWithValueAndInParameterOverloads_SelectsValueParameters() =>
        AssertResult(new InOperatorContext(), "Pair - Pair", typeof(string), "value");

    // C# rejects this expression as well, since neither operator is better: each passes a different parameter by reference.
    [Test]
    public void Parse_AmbiguousInParameterOperator_ReturnsError()
    {
        var parameter = Expression.Parameter(typeof(InOperatorContext), "c");
        var result = ExpressionParser.Parse("Pair + Pair", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo($"Operator '+' cannot be applied to operands of type '{typeof(Pair)}' and '{typeof(Pair)}'."));
    }

    [TestCase("-NullableInt", typeof(int?), -5)]
    [TestCase("-NullInt", typeof(int?), null)]
    [TestCase("-NullableByte", typeof(int?), -3)]
    [TestCase("~NullableByte", typeof(int?), -4)]
    [TestCase("-NullableChar", typeof(int?), -97)]
    [TestCase("+NullableChar", typeof(int?), 97)]
    [TestCase("-NullableUInt", typeof(long?), -4L)]
    [TestCase("~NullableDay", typeof(DayOfWeek?), ~DayOfWeek.Friday)]
    [TestCase("~NullDay", typeof(DayOfWeek?), null)]
    public void Evaluate_LiftedUnaryOperator_ReturnsNullableResult(string expression, Type type, object? expected) =>
        AssertNullableResult(expression, type, expected);

    // The comparison operators of Lanes return int and apply to operands of type Lanes.
    [TestCase("Lanes == Lanes", typeof(int), -1)]
    [TestCase("Lanes < Lanes", typeof(int), -1)]
    public void Evaluate_ComparisonWithNonBooleanResult_ReturnsResultOfOperator(string expression, Type type, object? expected) =>
        AssertNullableResult(expression, type, expected);

    [TestCase("Flag ? NullableInt : 1", typeof(int?), 5)]
    [TestCase("Flag ? 1 : NullableInt", typeof(int?), 1)]
    [TestCase("Flag ? NullableInt : NullableLong", typeof(long?), 5L)]
    [TestCase("Flag ? NullDay : Day", typeof(DayOfWeek?), null)]
    public void Evaluate_ConditionalWithNullableBranch_ReturnsNullableType(string expression, Type type, object? expected) =>
        AssertNullableResult(expression, type, expected);

    // As in C#, a value of an interface type converts implicitly to object and to the interfaces it inherits.
    [TestCase("Flag ? Obj : Comparable", typeof(object), "o")]
    [TestCase("!Flag ? Obj : Comparable", typeof(object), "c")]
    [TestCase("Flag ? Chars : Enumerable", typeof(System.Collections.IEnumerable), "ab")]
    [TestCase("Flag ? Enumerable : Chars", typeof(System.Collections.IEnumerable), "cd")]
    public void Evaluate_ConditionalWithInterfaceBranch_ReturnsTypeOfCSharp(string expression, Type type, object? expected) =>
        AssertResult(new ReferenceConversionContext(), expression, type, expected);

    [Test]
    public void Parse_ConditionalWithUnrelatedInterfaceBranches_ReturnsError()
    {
        var parameter = Expression.Parameter(typeof(ReferenceConversionContext), "c");
        var result = ExpressionParser.Parse("Flag ? Comparable : Convertible", new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(
            "Operator '?:' cannot be applied to operands of type 'System.IComparable' and 'System.IConvertible'."));
    }

    [TestCaseSource(nameof(StringAdditionWithUserDefinedOperatorSource))]
    public void Parse_StringAdditionWithUserDefinedOperator_BuildsTreeOfCSharp(string expression, LambdaExpression expected)
    {
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(expected.Parameters[0]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected.Body.ToString()));

        // The string form of the tree shows neither the operator method nor the type of the result.
        Assert.That(DescribeNodes(result.Value), Is.EqualTo(DescribeNodes(expected.Body)));
    }

    // As in C#, a user-defined operator applicable to the operands takes precedence over string concatenation.
    [TestCase("(Title + Name).Text", "tn")]
    [TestCase("(Title + NullName).Text", "t")]
    [TestCase("""(Title + Name + "x").Text""", "tnx")]
    [TestCase("(Subtitle + Name).Text", "sn")]
    [TestCase("(Name + Greeting).Text", "ng")]
    [TestCase("(Holder + Name).Value", "n")]
    [TestCase("(Badge + Name).Text", "bn")]
    [TestCase("(Note + Name).Text", "o, string n")]
    [TestCase("(Memo + Name).Text", "mn")]
    // Without an applicable user-defined operator, the operands are concatenated.
    [TestCase("Name + Title", "nTitle(t)")]
    [TestCase(""" "x" + Title + Name""", "xTitle(t)n")]
    [TestCase("Greeting + Name", "Greeting(g)n")]
    [TestCase("Name + Holder", "nHolder(h)")]
    [TestCase("NullableBadge + Name", "Badge { Text = nb }n")]
    public void Evaluate_StringAdditionWithUserDefinedOperator_ReturnsResultOfCSharp(string expression, string expected) =>
        AssertResult(new StringAdditionContext(), expression, typeof(string), expected);

    [TestCase("NullableDouble + NullableDecimal", "Operator '+' cannot be applied to operands of type 'System.Nullable`1[System.Double]' and 'System.Nullable`1[System.Decimal]'.")]
    [TestCase("NullableULong + NullableInt", "Operator '+' cannot be applied to operands of type 'System.Nullable`1[System.UInt64]' and 'System.Nullable`1[System.Int32]'.")]
    [TestCase("NullableInt << 1L", "Operator '<<' cannot be applied to operands of type 'System.Nullable`1[System.Int32]' and 'System.Int64'.")]
    [TestCase("NullableInt ?? \"x\"", "Operator '??' cannot be applied to operands of type 'System.Nullable`1[System.Int32]' and 'System.String'.")]
    [TestCase("-NullableDay", "Unary operator '-' cannot be applied to operand of type 'System.Nullable`1[System.DayOfWeek]'.")]
    [TestCase("+NullableDay", "Unary operator '+' cannot be applied to operand of type 'System.Nullable`1[System.DayOfWeek]'.")]
    [TestCase("-NullableULong", "Unary operator '-' cannot be applied to operand of type 'System.Nullable`1[System.UInt64]'.")]
    [TestCase("NullBool && true", "Cannot implicitly convert type 'System.Nullable`1[System.Boolean]' to 'System.Boolean'.")]
    [TestCase("null && NullBool", "Cannot implicitly convert type 'System.Nullable`1[System.Boolean]' to 'System.Boolean'.")]
    [TestCase("Flag ? NullableInt : 1L", "Operator '?:' cannot be applied to operands of type 'System.Nullable`1[System.Int32]' and 'System.Int64'.")]
    [TestCase("NullableLanes == NullLanes", "Operator '==' cannot be applied to operands of type 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]' and 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]'.")]
    [TestCase("NullableLanes != Lanes", "Operator '!=' cannot be applied to operands of type 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]' and 'Ramstack.Parsing.ExpressionParserTest+Lanes'.")]
    [TestCase("Lanes == NullableLanes", "Operator '==' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+Lanes' and 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]'.")]
    [TestCase("NullableLanes < NullLanes", "Operator '<' cannot be applied to operands of type 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]' and 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]'.")]
    [TestCase("Lanes >= NullableLanes", "Operator '>=' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+Lanes' and 'System.Nullable`1[Ramstack.Parsing.ExpressionParserTest+Lanes]'.")]
    public void Parse_NullableOperandsWithoutOperatorInCSharp_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    [TestCase("Count ?? null", "Operator '??' cannot be applied to operands of type 'System.Int32' and 'System.Object'.")]
    [TestCase("null ?? Count", "Operator '??' cannot be applied to operands of type 'System.Object' and 'System.Int32'.")]
    [TestCase("Date * null", "Operator '*' cannot be applied to operands of type 'System.DateTime' and 'System.Object'.")]
    [TestCase("Pair == null", "Operator '==' cannot be applied to operands of type 'System.Collections.Generic.KeyValuePair`2[System.Int32,System.Int32]' and 'System.Object'.")]
    [TestCase("NullPair < null", "Operator '<' cannot be applied to operands of type 'System.Nullable`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.Int32]]' and 'System.Object'.")]
    [TestCase("TimeZoneInfo.ClearCachedData() == null", "Operator '==' cannot be applied to operands of type 'System.Void' and 'System.Object'.")]
    [TestCase("null + TimeZoneInfo.ClearCachedData()", "Operator '+' cannot be applied to operands of type 'System.Object' and 'System.Void'.")]
    [TestCase("CycleA + null", "Operator '+' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+CycleA' and 'System.Object'.")]
    public void Parse_NullLiteralWithoutOperatorInCSharp_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    // As in C#, the null literal has no type, so it has no members and cannot be indexed.
    [TestCase("null.ToString()", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("(null).ToString()", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("((null)).GetHashCode()", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("null.Equals(null)", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("null.GetType()", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("null.Length", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("null.ToString().Length", "Operator '.' cannot be applied to operand of type '<null>'.")]
    [TestCase("null[0]", "Cannot apply indexing with [] to an expression of type '<null>'.")]
    [TestCase("(null)[0]", "Cannot apply indexing with [] to an expression of type '<null>'.")]
    public void Parse_MemberOfNullLiteral_ReturnsError(string expression, string expected)
    {
        var result = ExpressionParser.Parse(expression);

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    // A cast gives the null literal a type, so as in C#, its member is accessed and fails at run time.
    [Test]
    public void Evaluate_MemberOfCastNullLiteral_ThrowsNullReferenceException() =>
        Assert.That(() => ExpressionParser.Evaluate("(null :> string).Length"), Throws.TypeOf<NullReferenceException>());

    // Expression trees cannot contain values of ref struct types, and C# rejects such expressions as well.
    [TestCase("Chars == null", "Operator '==' cannot be applied to operands of type 'System.ReadOnlySpan`1[System.Char]' and 'System.Object'.")]
    [TestCase("Fragment + null", "Operator '+' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+Fragment' and 'System.Object'.")]
    public void Parse_NullLiteralOppositeRefStructOperand_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    [TestCase("Date - null", "op_Subtraction")]
    [TestCase("NullableDate - null", "op_Subtraction")]
    [TestCase("Span / null", "op_Division")]
    [TestCase("NullableSpan / null", "op_Division")]

    // Token converts to string, which implements IComparable, but a user-defined conversion to an interface type
    // does not exist, so neither conversion of the null literal is better.
    [TestCase("Slot + null", "op_Addition")]
    [TestCase("Coin + null", "op_Addition")]

    // Both Weight and Pound declare the conversion from Weight to Pound.
    [TestCase("Weight + null", "op_Implicit")]
    public void Parse_NullLiteralWithSeveralUserDefinedOperators_ReturnsAmbiguityError(string expression, string method)
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.StartWith("Ambiguous match found").And.Contain(method));
    }

    [Test]
    public void Parse_NullLiteralWithAmbiguousOperators_ListsOnlyOperatorsNotWorseThanOthers()
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse("Caption + null", new ContextAwareBinder(parameter));

        // The operator for object is worse than the others, so it is not listed.
        var expected = new[] { typeof(string), typeof(Uri) }
            .Select(type => typeof(Caption).GetMethod("op_Addition", [typeof(Caption), type])!)
            .Select(method => $"{method} (in {method.DeclaringType})");

        Assert.That(result.Success, Is.False);

        var lines = result.ErrorMessage!.Split("\r\n    ");
        Assert.That(lines[0], Is.EqualTo("Ambiguous match found:"));
        Assert.That(lines[1..], Is.EquivalentTo(expected));
    }

    // C# converts Depth to Depth? before the conversion operator to Yard, and such conversions of the operand
    // are not supported.
    [TestCase("Depth + null", "Operator '+' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+Depth' and 'System.Object'.")]
    public void Parse_NullLiteralOppositeOperandWithUnsupportedConversion_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    [Test]
    public void Parse_NullLiteralWithAmbiguousConversion_ListsMostSpecificConversionOperators()
    {
        var parameter = Expression.Parameter(typeof(NullableContext), "c");
        var result = ExpressionParser.Parse("Pin + null", new ContextAwareBinder(parameter));

        // The conversion from Paper is not listed, since Draft converts to Paper.
        var expected = new[] { typeof(string), typeof(Draft) }
            .Select(type => typeof(Pin).GetMethod("op_Implicit", [type])!)
            .Select(method => $"{method} (in {method.DeclaringType})");

        Assert.That(result.Success, Is.False);

        var lines = result.ErrorMessage!.Split("\r\n    ");
        Assert.That(lines[0], Is.EqualTo("Ambiguous match found:"));
        Assert.That(lines[1..], Is.EquivalentTo(expected));
    }

    [TestCase("Day + ByteValue", typeof(DayOfWeek), DayOfWeek.Saturday)]
    [TestCase("ShortValue + Day", typeof(DayOfWeek), DayOfWeek.Saturday)]
    [TestCase("Day + CharValue", typeof(DayOfWeek), (DayOfWeek)102)]
    [TestCase("Day - ByteValue", typeof(DayOfWeek), DayOfWeek.Thursday)]
    [TestCase("ByteValue - Day", typeof(DayOfWeek), (DayOfWeek)(-4))]
    [TestCase("Day - DayOfWeek.Monday", typeof(int), 4)]
    [TestCase("Day - Day", typeof(int), 0)]
    [TestCase("Day - 0", typeof(DayOfWeek), DayOfWeek.Friday)]
    [TestCase("Day - 0L", typeof(int), 5)]
    [TestCase("0 - Day", typeof(int), -5)]
    [TestCase("Level + ByteValue", typeof(ByteLevel), ByteLevel.High)]
    [TestCase("Level - NextLevel", typeof(byte), (byte)255)]
    [TestCase("Level - 0", typeof(byte), (byte)1)]
    [TestCase("NullableDay - DayOfWeek.Monday", typeof(int?), 4)]
    [TestCase("NullDay - Day", typeof(int?), null)]
    [TestCase("0 - NullableDay", typeof(int?), -5)]
    [TestCase("NullableDay + NullableByteValue", typeof(DayOfWeek?), DayOfWeek.Saturday)]
    [TestCase("NullableDay + null", typeof(DayOfWeek?), null)]
    [TestCase("null + NullableDay", typeof(DayOfWeek?), null)]
    [TestCase("NullableDay - null", typeof(int?), null)]
    [TestCase("Day + null", typeof(DayOfWeek?), null)]
    [TestCase("null + Day", typeof(DayOfWeek?), null)]
    [TestCase("Day - null", typeof(int?), null)]
    public void Evaluate_EnumAdditiveOperator_ReturnsTypeOfCSharp(string expression, Type type, object? expected) =>
        AssertResult(new EnumContext(), expression, type, expected);

    [TestCase("Day & 0", typeof(DayOfWeek), DayOfWeek.Sunday)]
    [TestCase("0u | Day", typeof(DayOfWeek), DayOfWeek.Friday)]
    [TestCase("Day ^ (0)", typeof(DayOfWeek), DayOfWeek.Friday)]
    [TestCase("Level | 0", typeof(ByteLevel), ByteLevel.Low)]
    [TestCase("NullableDay & 0L", typeof(DayOfWeek?), DayOfWeek.Sunday)]
    [TestCase("Day == 0", typeof(bool), false)]
    [TestCase("0x0 < Day", typeof(bool), true)]
    [TestCase("Day != 0ul", typeof(bool), true)]
    [TestCase("Level == 0", typeof(bool), false)]
    [TestCase("NullableDay > 0", typeof(bool), true)]
    [TestCase("NullDay == 0", typeof(bool), false)]
    public void Evaluate_EnumAndZeroLiteral_ConvertsZeroToEnum(string expression, Type type, object? expected) =>
        AssertResult(new EnumContext(), expression, type, expected);

    [TestCase("Level + IntValue", "Operator '+' cannot be applied to operands of type 'Ramstack.Parsing.ExpressionParserTest+ByteLevel' and 'System.Int32'.")]
    [TestCase("Day & ByteValue", "Operator '&' cannot be applied to operands of type 'System.DayOfWeek' and 'System.Byte'.")]
    [TestCase("Day == IntValue", "Operator '==' cannot be applied to operands of type 'System.DayOfWeek' and 'System.Int32'.")]
    [TestCase("Day == Level", "Operator '==' cannot be applied to operands of type 'System.DayOfWeek' and 'Ramstack.Parsing.ExpressionParserTest+ByteLevel'.")]
    [TestCase("NullableDay * 2", "Operator '*' cannot be applied to operands of type 'System.Nullable`1[System.DayOfWeek]' and 'System.Int32'.")]
    [TestCase("NullableDay >>> 1", "Operator '>>>' cannot be applied to operands of type 'System.Nullable`1[System.DayOfWeek]' and 'System.Int32'.")]
    [TestCase("NullableDay + NullableDay", "Operator '+' cannot be applied to operands of type 'System.Nullable`1[System.DayOfWeek]' and 'System.Nullable`1[System.DayOfWeek]'.")]
    [TestCase("NullableDay == 5", "Operator '==' cannot be applied to operands of type 'System.Nullable`1[System.DayOfWeek]' and 'System.Int32'.")]
    public void Parse_EnumOperandsWithoutOperatorInCSharp_ReturnsError(string expression, string expected)
    {
        var parameter = Expression.Parameter(typeof(EnumContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(ErrorsSource))]
    public void ParseErrorExpression(string expression, string expected)
    {
        var result = ExpressionParser.Parse(expression, new DefaultBinder());

        Console.WriteLine(result.ToString());

        Assert.That(result.Success, Is.False);
        Assert.That(result.ToString(), Is.EqualTo(expected));
    }

    [TestCase("a..b", "a", "..b")]
    [TestCase("1..5", "1", "..5")]
    [TestCase("x.y..z", "x.y", "..z")]
    public void Subparser_DotWithoutMember_StopsBeforeDot(string source, string expected, string rest)
    {
        var result = ExpressionParser.Subparser.Parse(source);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Value!.ToString(), Is.EqualTo(expected));
        Assert.That(source[result.Length..], Is.EqualTo(rest));
    }

    [TestCase("@true", 1)]
    [TestCase("@false + @null", 5)]
    [TestCase("Self.@true", 1)]
    [TestCase("Self.@null", 3)]
    [TestCase("@Value", 4)]
    [TestCase("Self.@Value", 4)]
    public void Evaluate_VerbatimIdentifier_ResolvesMemberByName(string expression, int expected) =>
        Assert.That(ExpressionParser.Evaluate(expression, new KeywordContext()), Is.EqualTo(expected));

    [TestCase("@true", "@true")]
    [TestCase("x.@null", "x.@null")]
    [TestCase("@false(1)[2]", "@false(1)[2]")]
    [TestCase("x :> @null", "(x :> @null)")]
    [TestCase("@trueValue", "trueValue")]
    [TestCase("@x.@y", "x.y")]
    [TestCase("1 :> @long", "(1 :> long)")]
    public void ToString_VerbatimIdentifier_PrefixesOnlyKeywords(string source, string expected) =>
        Assert.That(ExpressionParser.Parser.Parse(source).Value?.ToString(), Is.EqualTo(expected));

    [Test]
    public void MaxDepthTest()
    {
        // The literal is the first level, and each operator adds one more level.
        Assert.That(ExpressionParser.Parse(new string('-', 255) + "1").Success, Is.True);
        Assert.That(ExpressionParser.Parse(new string('-', 256) + "1").ToString(),
            Is.EqualTo("(1:258) The expression exceeds the maximum depth of 256."));

        Assert.That(ExpressionParser.Parse(string.Join("+", Enumerable.Repeat("1", 256))).Success, Is.True);
        Assert.That(ExpressionParser.Parse(string.Join("+", Enumerable.Repeat("1", 257))).Success, Is.False);
    }

    [TestCaseSource(nameof(DeepExpressionSource))]
    public void DeepExpressionTest(string expression)
    {
        var result = ExpressionParser.Parse(expression, new DefaultBinder());

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.EndWith("The expression exceeds the maximum depth of 256."));
    }

    [TestCaseSource(nameof(DeepNestingSource))]
    public void DeepNestingTest(string expression, int stackSize)
    {
        var result = RunOnThread(stackSize, () => ExpressionParser.Parse(expression, new DefaultBinder()));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.EndWith("The expression is nested too deeply."));
    }

    [TestCaseSource(nameof(StackBudgetSource))]
    public void StackBudgetTest(string expression)
    {
        // The default stack of a thread on Windows is 1 MB, so the expressions at the maximum depth
        // and moderately nested parentheses must be parsed and built on such a stack.
        var result = RunOnThread(1024 * 1024, () => ExpressionParser.Parse(expression, new DefaultBinder()));
        Assert.That(result.Success, Is.True, result.ErrorMessage);
    }

    [Test]
    public void DeepTreeBuildTest()
    {
        // The parser does not produce such a tree, but the tree can be created directly.
        Expr expr = new Expr.Literal(1);
        for (var i = 0; i < 100_000; i++)
            expr = new Expr.Unary(new Identifier("-"), UnaryType.Negate, expr);

        var builder = new ExpressionBuilder(new DefaultBinder());
        var exception = RunOnThread(1024 * 1024, () =>
        {
            try
            {
                builder.Visit(expr);
                return null;
            }
            catch (ParseErrorException e)
            {
                return e;
            }
        });

        Assert.That(exception?.Message, Is.EqualTo("The expression is nested too deeply."));
    }

    [TestCaseSource(nameof(ExpressionSource))]
    public void ParseExpressionTest(string source, string expected)
    {
        var result = ExpressionParser.Parse(source, new DefaultBinder());
        Assert.That(result.ToString(), Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(StringConcatSource))]
    public void StringConcatTest(string source, string expected)
    {
        var result = ExpressionParser.Parse(source, new DefaultBinder());
        Assert.That(result.ToString(), Is.EqualTo(expected));
    }

    [TestCase("1 :> long + 1", "((1 :> long) + 1)")]
    [TestCase("1 + 2 :> long", "(1 + (2 :> long))")]
    [TestCase("a == b :> bool", "(a == (b :> bool))")]
    [TestCase("-x :> int", "-((x :> int))")]
    [TestCase("a ? b : c :> int", "(a ? b : (c :> int))")]
    public void ToString_ConversionOperand_ParenthesizesConversion(string source, string expected) =>
        Assert.That(ExpressionParser.Parser.Parse(source).Value!.ToString(), Is.EqualTo(expected));

    [TestCaseSource(nameof(BuiltOperandSource))]
    public void ToString_BuiltTreeOperand_ParenthesizesOperand(Expr expr, string expected) =>
        Assert.That(expr.ToString(), Is.EqualTo(expected));

    private static IEnumerable<TestCaseData> BuiltOperandSource
    {
        get
        {
            // The parser wraps such operands in Expr.Parenthesized, but a tree can be built without it.
            var conditional = new Expr.Conditional(Reference("a"), Reference("b"), Reference("c"));
            var conversion = new Expr.Unary(new Identifier("object"), UnaryType.Convert, Reference("x"));

            yield return Case("conditional in binary",
                new Expr.Binary(new Identifier("+"), conditional, new Expr.Literal(1)),
                "((a ? b : c) + 1)");

            yield return Case("conditional in conversion",
                new Expr.Unary(new Identifier("int"), UnaryType.Convert, conditional),
                "((a ? b : c) :> int)");

            yield return Case("conversion in member access",
                new Expr.Call(new Expr.MemberAccess(conversion, Reference("ToString")), []),
                "(x :> object).ToString()");

            static Expr Reference(string name) =>
                new Expr.Reference(new Identifier(name));

            static TestCaseData Case(string name, Expr expr, string expected) =>
                new TestCaseData(expr, expected).SetArgDisplayNames(name);
        }
    }

    private static void AssertNullableResult(string expression, Type type, object? expected) =>
        AssertResult(new NullableContext(), expression, type, expected);

    private static void AssertResult<TContext>(TContext context, string expression, Type type, object? expected)
    {
        var parameter = Expression.Parameter(typeof(TContext), "c");
        var result = ExpressionParser.Parse(expression, new ContextAwareBinder(parameter));

        Assert.That(result.Success, Is.True, result.ErrorMessage);
        Assert.That(result.Value!.Type, Is.EqualTo(type));

        // Boxing loses the nullable type, so the type of the value is checked separately from the type of the expression.
        var body = Expression.Convert(result.Value, typeof(object));
        var value = Expression.Lambda<Func<TContext, object?>>(body, parameter).Compile()(context);

        Assert.That(value, Is.EqualTo(expected));
        Assert.That(value?.GetType(), Is.EqualTo(expected?.GetType()));
    }

    private static List<string> DescribeNodes(Expression expression)
    {
        var describer = new NodeDescriber();
        describer.Visit(expression);
        return describer.Nodes;
    }

    private static T RunOnThread<T>(int maxStackSize, Func<T> func)
    {
        var result = default(T);
        var exception = default(ExceptionDispatchInfo);

        var thread = new Thread(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception e)
            {
                exception = ExceptionDispatchInfo.Capture(e);
            }
        }, maxStackSize);

        thread.Start();
        thread.Join();

        exception?.Throw();
        return result!;
    }

    private static List<object[]> GetResource(string resourceName)
    {
        using var stream = typeof(ExpressionParserTest).Assembly.GetManifestResourceStream($"Ramstack.Parsing.Data.{resourceName}");
        using var reader = new StreamReader(stream!);

        var result = new List<object[]>();

        while (true)
        {
            string? s;
            string? e;

            while ((s = reader.ReadLine()) is not null)
                if (!string.IsNullOrWhiteSpace(s) && !s.StartsWith('#'))
                    break;

            while ((e = reader.ReadLine()) is not null)
                if (!string.IsNullOrWhiteSpace(e) && !e.StartsWith('#'))
                    break;

            if (s is null || e is null)
                break;

            s = s.Replace(@"\n", "\r\n");
            e = e.Replace(@"\n", "\r\n");

            result.Add([s, e]);
        }

        return result;
    }

    // Describes each node of a tree with its type and, for an operator, its method and lifted form.
    private sealed class NodeDescriber : ExpressionVisitor
    {
        public List<string> Nodes { get; } = [];

        public override Expression? Visit(Expression? node)
        {
            if (node is not null)
                Nodes.Add(node switch
                {
                    BinaryExpression binary => $"{binary.NodeType}: {binary.Type}, {binary.Method}, lifted: {binary.IsLifted}, {binary.IsLiftedToNull}",
                    UnaryExpression unary => $"{unary.NodeType}: {unary.Type}, {unary.Method}, lifted: {unary.IsLifted}, {unary.IsLiftedToNull}",
                    _ => $"{node.NodeType}: {node.Type}"
                });

            return base.Visit(node);
        }
    }

    public class UserInfo
    {
        public string? Name { get; set; }
        public string? LastName { get; set; }
    }

    public interface IValueContext
    {
        int Value { get; }
    }

    public class ValueContext : IValueContext
    {
        public int Value { get; } = 1;
        public int Extra { get; } = 2;
    }

    public interface IBaseInterface
    {
        int Value { get; }
        string this[int index] { get; }
        string Name();
        string Pick(int value);
        string Describe();

        // Declaring ToString in the interface makes the call 'Derived.ToString()' choose between
        // this method and Object.ToString, which have the same signature.
        string ToString();

        static string Create() => "IBaseInterface.Create";
    }

    public interface IDerivedInterface : IBaseInterface
    {
        new string Value { get; }
        new string Name();
        string Pick(long value);
    }

    public interface IListAndReadOnlyList : IList<int>, IReadOnlyList<int>;

    public interface IConsumer<in T>
    {
        string Pick(T value);
    }

    // IConsumer<string> is assignable from IConsumer<object> by contravariance,
    // but neither is a base interface of the other.
    public interface IBothConsumers : IConsumer<object>, IConsumer<string>;

    public class BothConsumers : IBothConsumers
    {
        string IConsumer<object>.Pick(object value) => "IConsumer<object>.Pick(object)";
        string IConsumer<string>.Pick(string value) => "IConsumer<string>.Pick(string)";
    }

    public interface IProducer<out T>
    {
        T Value { get; }
    }

    // IProducer<object> is assignable from IProducer<string> by covariance,
    // but neither is a base interface of the other.
    public interface IBothProducers : IProducer<object>, IProducer<string>;

    public class InterfaceImplementation : IDerivedInterface
    {
        int IBaseInterface.Value => 1;
        string IDerivedInterface.Value => "IDerivedInterface.Value";
        public string this[int index] => $"item {index}";
        string IBaseInterface.Name() => "IBaseInterface.Name";
        string IDerivedInterface.Name() => "IDerivedInterface.Name";
        string IBaseInterface.Pick(int value) => "IBaseInterface.Pick(int)";
        string IDerivedInterface.Pick(long value) => "IDerivedInterface.Pick(long)";
        public string Describe() => "InterfaceImplementation.Describe";
        public override string ToString() => "InterfaceImplementation";
    }

    public class InterfaceContext
    {
        public IList<int> List { get; } = new List<int> { 1, 2, 3 };
        public IReadOnlyList<int> ReadOnly { get; } = new List<int> { 1, 2, 3 };
        public IDerivedInterface Derived { get; } = new InterfaceImplementation();
        public IListAndReadOnlyList? Both { get; }
        public IBothConsumers Consumers { get; } = new BothConsumers();
        public IBothProducers? Producers { get; }
    }

    private class BaseMembers
    {
        public const int InheritedField = 3;
        public static int ImportedMember => 1;
        public static int InheritedProperty => 4;
        public readonly int Field = 1;
        public int Property { get; } = 1;

        public static int InheritedMethod() => 5;
    }

    private sealed class DerivedMembers : BaseMembers
    {
        public static new int ImportedMember => 2;
        public new readonly int Field = 2;
        public new string Property { get; } = "derived";
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The tests resolve instance method overloads.")]
    private class BaseOverloads
    {
        public string this[int index] => "BaseOverloads.this[int]";

        public string Pick(int value) => "BaseOverloads.Pick(int)";
        public string Pick(string value) => "BaseOverloads.Pick(string)";
        public virtual string Overridden(int value) => "BaseOverloads.Overridden(int)";
        public string Optional() => "BaseOverloads.Optional()";
        public string Covariant(int value) => "BaseOverloads.Covariant(int)";
        public virtual object Covariant(long value) => "BaseOverloads.Covariant(long)";

        public static string Create(int value) => "BaseOverloads.Create(int)";
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The tests resolve instance method overloads.")]
    private sealed class DerivedOverloads : BaseOverloads
    {
        public string this[long index] => "DerivedOverloads.this[long]";

        public string Pick(long value) => "DerivedOverloads.Pick(long)";

        // In C#, an override belongs to the class that introduced the method,
        // so the overload declared here hides it.
        public override string Overridden(int value) => "DerivedOverloads.Overridden(int)";
        public string Overridden(long value) => "DerivedOverloads.Overridden(long)";
        public string Optional(int value = 0) => "DerivedOverloads.Optional(int)";

        // A covariant return override also belongs to the base class, so it does not hide
        // Covariant(int), although reflection reports it as a new method of this class.
        public override string Covariant(long value) => "DerivedOverloads.Covariant(long)";

        public static string Create(long value) => "DerivedOverloads.Create(long)";
    }

    private interface IStaticOverloads
    {
        static string Create(int value) => "IStaticOverloads.Create(int)";
    }

    // Unrelated to IStaticOverloads: in C#, a method of a class other than Object
    // hides the methods of every interface.
    private sealed class ClassOverloads
    {
        public static string Create(long value) => "ClassOverloads.Create(long)";
    }

    // An interface is not a base type of a struct, so its methods are not hidden.
    private struct StructOverloads : IStaticOverloads
    {
        public static string Create(long value) => "StructOverloads.Create(long)";
    }

    // The base class only makes the hierarchy deeper than that of BaseOverloads.
    private class UnrelatedBase;

    private sealed class UnrelatedOverloads : UnrelatedBase
    {
        public static string Create(int value) => "UnrelatedOverloads.Create(int)";
    }

    public class LogicalNotContext
    {
        public bool Flag { get; } = true;
        public bool? NullableFlag { get; } = false;
        public LogicalNotOperand WithLogicalNot { get; } = new();
        public DerivedLogicalNotOperand WithInheritedLogicalNot { get; } = new();
        public LogicalNotStruct? NullableWithLogicalNot { get; } = new LogicalNotStruct();
        public OnesComplementOperand WithOnesComplement { get; } = new();
    }

    public class LogicalNotOperand
    {
        public static bool operator !(LogicalNotOperand _) => true;
    }

    public class DerivedLogicalNotOperand : LogicalNotOperand;

    public struct LogicalNotStruct
    {
        public static bool operator !(LogicalNotStruct _) => true;
    }

    public class OnesComplementOperand
    {
        public static bool operator ~(OnesComplementOperand _) => true;
    }

    public class OverloadContext
    {
        public static string Pick(char _) => "char";
        public static string Pick(int _) => "int";
        public static string OnlyChar(char _) => "char";

        public static string WithDefault(int a) => "(int)";
        public static string WithDefault(int a, int b = 0) => "(int, int = 0)";

        public static string ParamsOrDefault(int a, params int[] rest) => "(int, params int[])";
        public static string ParamsOrDefault(int a, int b = 0) => "(int, int = 0)";

        public static string Expanded(int a, params int[] rest) => "(int, params int[])";
        public static string Expanded(int a, int b, params int[] rest) => "(int, int, params int[])";

        public static string ExpandedOrDefault(int a, params int[] rest) => "(int, params int[])";
        public static string ExpandedOrDefault(int a, int b = 0, params int[] rest) => "(int, int = 0, params int[])";

        public static string BothDefaults(int a, int b = 0) => "(int, int = 0)";
        public static string BothDefaults(int a, int b = 0, int c = 0) => "(int, int = 0, int = 0)";

        public static string ExpandedBothDefaults(int a, int b = 0, params int[] rest) => "(int, int = 0, params int[])";
        public static string ExpandedBothDefaults(int a, int b = 0, int c = 0, params int[] rest) => "(int, int = 0, int = 0, params int[])";

        public string[] Words { get; } = ["a", "b"];

        // The first two overloads are ambiguous for a string array, and the last one is better than both.
        public static string Later(object[] _) => "object[]";
        public static string Later(IEnumerable<string> _) => "IEnumerable<string>";
        public static string Later(string[] _) => "string[]";

        // The last overload is better than the first one, but neither it nor any other overload is better
        // than all the others, so a call with two strings is ambiguous.
        public static string NoBest(object a, string b) => "(object, string)";
        public static string NoBest(string a, object b) => "(string, object)";
        public static string NoBest(IComparable a, string b) => "(IComparable, string)";
    }

    public class NullableParameterContext
    {
        public NullableParameterContext Self => this;

        public int Count { get; } = 3;
        public int? Limit { get; } = 5;
        public int? NoLimit { get; }
        public ushort Port { get; } = 80;

        public string this[long? index] => $"[{index}]";

        public static string Total(long? x) => Format(x);
        public static string TotalIn(in long? x) => Format(x);
        public static string Average(double? x) => Format(x);
        public static string Price(decimal? x) => Format(x);
        public static string Sum(params long?[] values) => string.Join(", ", values.Select(v => Format(v)));
        public static string NotNullable(long x) => Format(x);
        public static string OnDay(DayOfWeek? x) => Format(x);

        public static string Pick(long? _) => "long?";
        public static string Pick(double? _) => "double?";

        public static string LongOrObject(object _) => "object";
        public static string LongOrObject(long? _) => "long?";

        public static string LongOrUInt(uint? _) => "uint?";
        public static string LongOrUInt(long _) => "long";

        public static string LongOrULong(ulong _) => "ulong";
        public static string LongOrULong(long _) => "long";

        public static string DoubleOrLong(double _) => "double";
        public static string DoubleOrLong(long? _) => "long?";

        // Neither first parameter is better for an int, so the second one decides.
        public static string TwoParameters(double a, double? b) => "(double, double?)";
        public static string TwoParameters(int? a, long b) => "(int?, long)";

        private static string Format<T>(T value) =>
            value?.ToString() ?? "null";
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The tests resolve instance methods.")]
    public class FallbackContext
    {
        public FallbackContext Self => this;

        public string Abs(string value) => "context.Abs(string)";
        public int Length(string value) => value.Length;

        public string Trim(string value) => "context.Trim(string)";
        public static string Trim(int value) => "Trim(int)";

        public string Pow(object x, double y) => "context.Pow(object, double)";
        public string Pow(double x, object y) => "context.Pow(double, object)";
    }

    public class AmbiguousContext
    {
        public AmbiguousIndexer Choices { get; } = new();

        public static string Choose(int a, int b) => "(int, int)";
        public static string Choose(object a, string b) => "(object, string)";
        public static string Choose(string a, object b) => "(string, object)";
        public static string Choose(IComparable a, string b) => "(IComparable, string)";
    }

    public class AmbiguousIndexer
    {
        public string this[int a, int b] => "[int, int]";
        public string this[object a, string b] => "[object, string]";
        public string this[string a, object b] => "[string, object]";
        public string this[IComparable a, string b] => "[IComparable, string]";
    }

    public class IndexerContext
    {
        public MixedAccessors Mixed { get; } = new();
        public WriteOnlyIndexer WriteOnly { get; } = new();
        public RenamedIndexer Renamed { get; } = new();
        public DerivedIndexer Derived { get; } = new();
        public string Str { get; } = "abc";
        public List<int> List { get; } = [1, 2];
        public Dictionary<string, int> Map { get; } = new() { ["a"] = 1 };
        public IndexerContext Self => this;

        public string this[int index] => $"context {index}";
    }

    public class RenamedIndexer
    {
        [IndexerName("At")]
        public string this[int index] => $"at {index}";
        public string Item { get; } = "renamed item";
    }

    public class ItemPropertyBase
    {
        public string Item { get; } = "base item";
    }

    public class DerivedIndexer : ItemPropertyBase
    {
        public string this[int index] => $"derived {index}";
    }

    public class MixedAccessors
    {
        private string? _name;

        public string this[int index] => $"item {index}";
        public string this[string key] { set { } }
        public string Name { set => _name = value; }
    }

    public class WriteOnlyIndexer
    {
        public string this[int index] { set { } }
    }

    public class AccessorContext
    {
        private string _value = "value";
        private Func<int, int> _delegate = x => x;

        public string PrivateGetter { private get => _value; set => _value = value; }
        public string ProtectedGetter { protected get => _value; set => _value = value; }
        public string InternalGetter { internal get => _value; set => _value = value; }
        public string WriteOnly { set => _value = value; }
        public static string StaticPrivateGetter { private get => "static"; set { } }
        public Func<int, int> PrivateDelegate { private get => _delegate; set => _delegate = value; }
        public PrivateGetterIndexer PrivateIndexer { get; } = new();
        public OverloadedIndexer Overloaded { get; } = new();
        public AccessorContext Self => this;
    }

    public class PrivateGetterIndexer
    {
        public string this[int index] { private get => "private"; set { } }
    }

    public class OverloadedIndexer
    {
        public string this[int index] { private get => "private"; set { } }
        public string this[long index] => $"long {index}";
    }

    public class ParamArrayContext
    {
        public string[] Words { get; } = ["a", "b"];
        public int[] Numbers { get; } = [1, 2, 3];
        public object[] Objects { get; } = ["x", 1];

        public static int Sum(params int[] values) => values.Sum();
        public static int Count(params object[] values) => values.Length;
        public bool IsWords(params string[] values) => ReferenceEquals(values, Words);
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The tests resolve instance members.")]
    public class ArrayConversionContext
    {
        public bool Flag => true;
        public int[] Numbers { get; } = [-1, 2];
        public uint[] Naturals { get; } = [1, 2];
        public DayOfWeek[] Days { get; } = [DayOfWeek.Friday];
        public string[] Words { get; } = ["a", "b"];
        public object[] Objects { get; } = ["o"];
        public int[][] Jagged { get; } = [[-1], [2]];
        public string[][] JaggedWords { get; } = [["a"]];
        public int[,] Matrix { get; } = new int[,] { { -1 } };
        public List<int[]> ArrayList { get; } = [[-1]];
        public List<string[]> WordsList { get; } = [["a"]];
        public IEnumerable<int[]> ArraySequence { get; } = [[-1]];
        public IEnumerable<uint[]> UnsignedArraySequence { get; } = [[1]];
        public NumberBatch Batch { get; }
        public NumberBatch? NullBatch { get; }
        public UnsignedReader Reader { get; } = new();

        public Func<uint[], uint> FirstFunc { get; } = values => values[0];
        public Func<IEnumerable<uint>, uint> SumFunc { get; } = values => values.Aggregate((x, y) => x + y);
        public Func<int[]> Factory { get; } = () => [-1];
        public Func<uint[]> UnsignedFactory { get; } = () => [1];
        public Func<string[]> WordsFactory { get; } = () => ["a"];
        public Action<int[]> Handler { get; } = _ => { };
        public Action<object[]> ObjectsHandler { get; } = _ => { };

        public static uint First(uint[] values) => values[0];
        public static uint FirstOf(params uint[] values) => values[0];
        public static int FirstInt(params int[] values) => values[0];
        public static int CountArrays(params uint[][] values) => values.Length;
        public static int CountObjects(params object[] values) => values.Length;

        public static string TakeJagged(uint[][] _) => "uint[][]";
        public static string TakeMatrix(uint[,] _) => "uint[,]";
        public static string TakeSequence(IEnumerable<uint> _) => "IEnumerable<uint>";
        public static string TakeList(IList<uint> _) => "IList<uint>";
        public static string TakeReadOnlyList(IReadOnlyList<uint> _) => "IReadOnlyList<uint>";
        public static string TakeArrays(IEnumerable<uint[]> _) => "IEnumerable<uint[]>";
        public static string TakeSequences(IEnumerable<IEnumerable<uint>> _) => "IEnumerable<IEnumerable<uint>>";
        public static string TakeFactory(Func<uint[]> _) => "Func<uint[]>";
        public static string TakeHandler(Action<uint[]> _) => "Action<uint[]>";

        public static string TakeObjects(IEnumerable<object> _) => "IEnumerable<object>";
        public static string TakeObjectList(IList<object> _) => "IList<object>";
        public static string TakeObjectArrays(IEnumerable<object[]> _) => "IEnumerable<object[]>";
        public static string TakeNumberSequences(IEnumerable<IEnumerable<int>> _) => "IEnumerable<IEnumerable<int>>";
        public static string TakeSequenceArray(IEnumerable<int>[] _) => "IEnumerable<int>[]";
        public static string TakeObjectFactory(Func<object[]> _) => "Func<object[]>";
        public static string TakeWordsHandler(Action<string[]> _) => "Action<string[]>";
        public static string TakeUntyped(Array _) => "Array";

        public static string Choose(uint[] _) => "uint[]";
        public static string Choose(object _) => "object";
        public static string ChooseArrays(IEnumerable<int[]> _) => "IEnumerable<int[]>";
        public static string ChooseArrays(IEnumerable<uint[]> _) => "IEnumerable<uint[]>";
    }

    public struct NumberBatch : IEnumerable<int[]>
    {
        public readonly IEnumerator<int[]> GetEnumerator() => Enumerable.Empty<int[]>().GetEnumerator();

        readonly System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The tests resolve an indexer.")]
    public class UnsignedReader
    {
        public string this[uint[] values] => $"[{values[0]}]";

        public static string operator +(UnsignedReader _, uint[] values) => $"+{values[0]}";
        public static string operator -(UnsignedReader _, in uint[] values) => $"-{values[0]}";
        public static string operator *(UnsignedReader _, object[] values) => $"*{values[0]}";
    }

    public class DelegateContext
    {
        private readonly Func<int, int> _adder = x => x + 2;

        public Func<int, int> Doubler { get; } = x => x * 2;
        public Func<decimal, string> Halver { get; } = x => (x / 2).ToString(CultureInfo.InvariantCulture);
        public Func<long?, long?> Negator { get; } = x => -x;
        public Func<byte, int> Small { get; } = x => x;
        public Func<sbyte, int> Offset { get; } = x => x;
        public Func<ulong, ulong> Huge { get; } = x => x;
        public Func<DayOfWeek, string> Day { get; } = day => day.ToString();
        public Func<Tag, string?> Describe { get; } = tag => tag.Text;
        public Func<string?, int> Length { get; } = text => text?.Length ?? -1;
        public Func<int?, int> Optional { get; } = x => x ?? -1;
        public Joiner Join { get; } = values => values is null ? "<null array>" : string.Join(",", values.Select(v => v ?? "<null>"));
        public Scaler Scale { get; } = (x, factor) => x * factor;
        public string?[] Words { get; } = ["x", "y"];
        public Delegate Untyped { get; } = () => 1;
        public MulticastDelegate Multicast { get; } = () => 1;
        public DelegateContext Self => this;
        public bool Flag { get; } = true;
        public Func<int, int>? Missing { get; }
        public Func<int, int>[] Funcs { get; } = [x => x + 100];
        public List<Func<int, int>> FuncList { get; } = [x => x + 200];
        public Func<Func<int, int>> Factory { get; } = () => x => x + 4;

        public Func<int, int> GetFunc() => _adder;
        public static Func<int, int> GetStaticFunc() => x => x + 3;
        public Delegate GetUntyped() => Untyped;
    }

    public delegate string Joiner(params string?[]? values);

    public delegate int Scaler(int x, int factor = 2);

    public static class StaticDelegates
    {
        public static Func<int, int> Tripler { get; } = x => x * 3;

        public static Func<int, int> GetTripler() => Tripler;
    }

    public class ConversionContext
    {
        public string? Missing { get; }
        public bool Flag { get; } = true;
        public ConvertibleToString StringOnly { get; } = new();
        public ConvertibleToStringAndBool StringAndBool { get; } = new();
        public ConvertibleToBool BoolOnly { get; } = new();
    }

    public class ConvertibleToString
    {
        public static implicit operator string(ConvertibleToString _) => "string";
    }

    public class ConvertibleToStringAndBool
    {
        public static implicit operator string(ConvertibleToStringAndBool _) => "string";
        public static implicit operator bool(ConvertibleToStringAndBool _) => true;
    }

    public class ConvertibleToBool
    {
        public static implicit operator bool(ConvertibleToBool _) => true;
    }

    public class OptionalContext
    {
        public static string Defaults(int number = 1, DayOfWeek? day = DayOfWeek.Monday, Guid id = default, string? text = null) =>
            $"{number} {day} {id == Guid.Empty} {text ?? "null"}";

        public static string Mixed(int a, int b = 2, params int[] rest) =>
            $"{a} {b} {rest.Length}";

        public static string WithMissing([Optional] object value, [Optional] int number) =>
            $"{value.GetType().Name} {number}";
    }

    public class NullableContext
    {
        public int? NullableInt { get; } = 5;
        public int? NullInt { get; }
        public long? NullableLong { get; } = 7;
        public byte? NullableByte { get; } = 3;
        public char? NullableChar { get; } = 'a';
        public uint? NullableUInt { get; } = 4;
        public ulong? NullableULong { get; } = 8;
        public double? NullableDouble { get; } = 1.5;
        public decimal? NullableDecimal { get; } = 2.5m;
        public bool? NullableTrue { get; } = true;
        public bool? NullBool { get; }
        public DayOfWeek? NullableDay { get; } = DayOfWeek.Friday;
        public DayOfWeek? NullDay { get; }
        public DateTime? NullableDate { get; } = new DateTime(2020, 1, 2);
        public TimeSpan? NullableSpan { get; } = TimeSpan.FromHours(1);
        public Complex? NullableComplex { get; } = new(1, 2);
        public BigInteger? NullableBigInteger { get; } = 5;
        public KeyValuePair<int, int>? NullablePair { get; } = new(1, 2);
        public KeyValuePair<int, int>? NullPair { get; }
        public Lanes Lanes { get; }
        public Lanes? NullableLanes { get; } = new Lanes();
        public Lanes? NullLanes { get; }
        public int Count { get; } = 3;
        public long Big { get; } = 10;
        public bool Flag { get; } = true;
        public DayOfWeek Day { get; } = DayOfWeek.Monday;
        public DateTime Date { get; } = new DateTime(2020, 1, 1);
        public TimeSpan Span { get; } = TimeSpan.FromHours(1);
        public Half Ratio { get; } = (Half)0.5;
        public KeyValuePair<int, int> Pair { get; } = new(1, 2);
        public Label Label { get; } = new("a");
        public Label? NullableLabel { get; } = new("a");
        public Tally? NullableTally { get; } = new(2);
        public Gauge Gauge { get; } = new(1);
        public Fragment Fragment { get; }
        public Marker Marker { get; }
        public Caption Caption { get; }
        public Chain Chain { get; }
        public CycleA CycleA { get; }
        public Stamp Stamp { get; }
        public Pass? NullablePass { get; } = new(1);
        public Folder Folder { get; }
        public Thermometer Thermometer { get; }
        public Slot Slot { get; }
        public Score Score { get; }
        public Score? NullableScore { get; } = new(1);
        public ArraySegment<int> Segment { get; }
        public Tag Tag { get; } = new("a");
        public Tag? NullableTag { get; } = new("a");
        public Grade Grade { get; } = new(1);
        public Pin Pin { get; }
        public Box Box { get; } = new(1);
        public Box? NullableBox { get; } = new(1);
        public Rank Rank { get; }
        public Rank? NullableRank { get; } = new(1);
        public Route Route { get; } = new(1);
        public Route? NullableRoute { get; } = new(1);
        public Width Width { get; } = new(1);
        public Height Height { get; } = new(1);
        public Depth Depth { get; }
        public Coin Coin { get; }
        public Weight Weight { get; }
        public static ReadOnlySpan<char> Chars => "abc";
    }

    public readonly record struct Label(string Text)
    {
        public static Label operator +(Label label, string? suffix) =>
            new(label.Text + (suffix ?? "<null>"));

        public static Label operator +(Label x, Label y) =>
            new(x.Text + y.Text);
    }

    public readonly record struct Tally(int Count)
    {
        public static Tally? operator +(Tally? x, Tally? y) =>
            new Tally((x?.Count ?? 0) + (y?.Count ?? 0));
    }

    public readonly struct Marker : IEquatable<Marker>
    {
        public static bool operator ==(Marker x, Marker? y) =>
            true;

        public static bool operator !=(Marker x, Marker? y) =>
            false;

        public static Marker operator +(Marker x, int? y) =>
            x;

        public static Marker operator +(int? x, Marker y) =>
            y;

        // For the null literal, C# selects the operators above, since Marker? and int? convert to object.
        public static bool operator ==(Marker x, object? y) =>
            false;

        public static bool operator !=(Marker x, object? y) =>
            true;

        public static Marker operator +(Marker x, object? y) =>
            x;

        public static Marker operator +(object? x, Marker y) =>
            y;

        public bool Equals(Marker other) =>
            true;

        public override bool Equals(object? obj) =>
            obj is Marker;

        public override int GetHashCode() =>
            0;
    }

    // The comparison operators return a mask of the lanes that satisfy the comparison rather than bool,
    // so they have no lifted forms.
    public readonly struct Lanes : IEquatable<Lanes>
    {
        public static int operator ==(Lanes x, Lanes y) =>
            -1;

        public static int operator !=(Lanes x, Lanes y) =>
            0;

        public static int operator <(Lanes x, Lanes y) =>
            -1;

        public static int operator >(Lanes x, Lanes y) =>
            0;

        public static int operator <=(Lanes x, Lanes y) =>
            -1;

        public static int operator >=(Lanes x, Lanes y) =>
            -1;

        public bool Equals(Lanes other) =>
            true;

        public override bool Equals(object? obj) =>
            obj is Lanes;

        public override int GetHashCode() =>
            0;
    }

    public readonly record struct Stamp(int Value)
    {
        public static Stamp operator +(Stamp? x, StampNote? y) =>
            new(1);

        public static Stamp operator +(StampNote? x, Stamp? y) =>
            new(1);
    }

    // The null literal has no type, so C# does not consider these operators for Stamp and null.
    public sealed class StampNote
    {
        public static Stamp operator +(Stamp x, StampNote? y) =>
            new(2);

        public static Stamp operator +(StampNote? x, Stamp y) =>
            new(2);
    }

    public readonly struct Fragment
    {
        public static Fragment operator +(Fragment x, ReadOnlySpan<char> y) =>
            x;
    }

    public readonly record struct Gauge(int Value)
    {
        public static Gauge operator +(Gauge x, int y) =>
            new(x.Value + y);

        // Has the same parameter types as the lifted form of the operator above.
        public static Gauge? operator +(Gauge? x, int? y) =>
            new Gauge(-1);
    }

    public readonly record struct Caption(string Text)
    {
        public static Caption operator +(Caption x, string? y) =>
            x;

        public static Caption operator +(Caption x, Uri? y) =>
            x;

        // The conversion of the null literal to string or Uri is better than to object.
        public static Caption operator +(Caption x, object? y) =>
            x;
    }

    // ChainStart converts to ChainMiddle, and ChainMiddle to ChainEnd, but ChainStart does not convert to ChainEnd.
    // The operator for ChainStart is the only one that no other operator is better than, though it is not better
    // than the operator for ChainEnd.
    public readonly record struct Chain(int Value)
    {
        public static Chain operator +(Chain x, ChainStart y) =>
            x;

        public static Chain operator +(Chain x, ChainMiddle y) =>
            x;

        public static Chain operator +(Chain x, ChainEnd y) =>
            x;
    }

    public readonly record struct ChainStart(int Value)
    {
        public static implicit operator ChainMiddle(ChainStart value) =>
            new(value.Value);
    }

    public readonly record struct ChainMiddle(int Value)
    {
        public static implicit operator ChainEnd(ChainMiddle value) =>
            new(value.Value);
    }

    public readonly record struct ChainEnd(int Value);

    // CycleA converts to CycleB, CycleB to CycleC, and CycleC to CycleA, so each operator of CycleA
    // has another operator that is better than it.
    public readonly record struct CycleA(int Value)
    {
        public static implicit operator CycleB(CycleA value) =>
            new(value.Value);

        public static CycleA operator +(CycleA x, CycleA y) =>
            x;

        public static CycleA operator +(CycleA x, CycleB y) =>
            x;

        public static CycleA operator +(CycleA x, CycleC y) =>
            x;
    }

    public readonly record struct CycleB(int Value)
    {
        public static implicit operator CycleC(CycleB value) =>
            new(value.Value);
    }

    public readonly record struct CycleC(int Value)
    {
        public static implicit operator CycleA(CycleC value) =>
            new(value.Value);
    }

    public readonly record struct Pass(int Value)
    {
        public static implicit operator PassText(Pass? value) =>
            new();

        public static Pass? operator +(Pass? x, Pass? y) =>
            new Pass(1);

        public static Pass? operator +(Pass? x, PassText? y) =>
            new Pass(2);
    }

    public sealed class PassText;

    public readonly record struct Folder(int Value)
    {
        public static Folder operator +(Folder x, Draft? y) =>
            new(1);

        public static Folder operator +(Folder x, Document? y) =>
            new(2);
    }

    public class Paper
    {
        public static implicit operator Document(Paper paper) =>
            new();
    }

    public sealed class Draft : Paper;

    public sealed class Document;

    public readonly record struct Thermometer(int Value)
    {
        public static Thermometer operator +(Thermometer x, Celsius y) =>
            x;

        public static Thermometer operator +(Thermometer x, Kelvin y) =>
            x;
    }

    public readonly record struct Celsius(double Degrees)
    {
        public static implicit operator Kelvin?(Celsius? value) =>
            value is { } celsius ? new Kelvin(celsius.Degrees + 273.15) : null;
    }

    public readonly record struct Kelvin(double Degrees);

    public readonly record struct Slot(int Value)
    {
        public static Slot operator +(Slot x, Token? y) =>
            new(1);

        public static Slot operator +(Slot x, IComparable? y) =>
            new(2);
    }

    public sealed class Token
    {
        public static implicit operator string(Token token) =>
            "";
    }

    public readonly record struct Score(int Value)
    {
        public static Score operator +(Score x, Bonus y) =>
            new(x.Value + y.Value);

        public static Score operator +(Bonus x, Score y) =>
            new(x.Value + y.Value);
    }

    // The null literal has no type, so C# does not consider these operators for Score and null.
    public readonly record struct Bonus(int Value)
    {
        public static Score? operator +(Score? x, Bonus? y) =>
            new Score(-1);

        public static Score? operator +(Bonus? x, Score? y) =>
            new Score(-1);
    }

    public readonly record struct Tag(string? Text)
    {
        public static implicit operator Tag(string? text) =>
            new(text ?? "<null>");

        public static Tag operator +(Tag x, Tag y) =>
            new(x.Text + y.Text);
    }

    public readonly record struct Grade(int Value)
    {
        public static implicit operator Grade(int? value) =>
            new(value ?? -1);

        public static implicit operator Grade(long? value) =>
            new(-2);

        public static Grade operator +(Grade x, Grade y) =>
            new(x.Value + y.Value);
    }

    // The null literal converts to string, Draft, and Paper, and neither string nor Draft converts to the other,
    // so the conversion of the null literal to Pin is ambiguous.
    public readonly record struct Pin(int Value)
    {
        public static implicit operator Pin(string? text) =>
            new(1);

        public static implicit operator Pin(Draft? draft) =>
            new(2);

        public static implicit operator Pin(Paper? paper) =>
            new(3);

        public static Pin operator +(Pin x, Pin y) =>
            x;

        public static Pin operator -(Pin x, Pin y) =>
            new(1);

        public static Pin operator -(Pin x, string? y) =>
            new(2);
    }

    public readonly record struct Box(int Value)
    {
        public static Box operator +(object? x, Box? y) =>
            new(x is null ? -1 : 1);
    }

    public readonly record struct Rank(int Value) : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) =>
            Value.ToString(format, formatProvider);

        public static Rank operator +(IFormattable? x, Rank? y) =>
            new(1);

        public static Rank operator +(object? x, Rank? y) =>
            new(2);
    }

    public readonly record struct Route(int Value)
    {
        public static implicit operator Meter(Route route) =>
            new(route.Value);

        public static Route operator +(Meter x, Route y) =>
            new(x.Value + y.Value);
    }

    public readonly record struct Meter(int Value);

    public readonly record struct Width(int Value)
    {
        public static Width operator +(Inch x, Width? y) =>
            new(x.Value);
    }

    public readonly record struct Inch(int Value)
    {
        public static implicit operator Inch(Width width) =>
            new(width.Value * 10);
    }

    public readonly record struct Height(int Value)
    {
        public static implicit operator Foot?(Height height) =>
            new Foot(height.Value * 10);

        public static Height operator +(Foot? x, Height? y) =>
            new(x?.Value ?? -1);
    }

    public readonly record struct Foot(int Value);

    public readonly record struct Depth(int Value)
    {
        public static implicit operator Yard(Depth? depth) =>
            new(depth?.Value ?? -1);

        public static Depth operator +(Yard x, Depth? y) =>
            new(x.Value);
    }

    public readonly record struct Yard(int Value);

    // Coin? converts to int?, so it is a better conversion target. The operator with the parameter Coin? for
    // the operand of type Coin is better for the operand, and the other operator is better for the null literal.
    public readonly record struct Coin(int Value)
    {
        public static implicit operator int(Coin coin) =>
            coin.Value;

        public static Coin operator +(int? x, Coin? y) =>
            new(1);

        public static Coin operator +(Coin? x, int? y) =>
            new(2);
    }

    public readonly record struct Weight(int Value)
    {
        public static implicit operator Pound(Weight weight) =>
            new(1);

        public static Weight operator +(Pound x, Weight? y) =>
            new(x.Value);
    }

    public readonly record struct Pound(int Value)
    {
        public static implicit operator Pound(Weight weight) =>
            new(2);
    }

    public enum ByteLevel : byte
    {
        Low = 1,
        High = 2
    }

    public class EnumContext
    {
        public DayOfWeek Day { get; } = DayOfWeek.Friday;
        public DayOfWeek? NullableDay { get; } = DayOfWeek.Friday;
        public DayOfWeek? NullDay { get; }
        public ByteLevel Level { get; } = ByteLevel.Low;
        public ByteLevel NextLevel { get; } = ByteLevel.High;
        public byte ByteValue { get; } = 1;
        public byte? NullableByteValue { get; } = 1;
        public short ShortValue { get; } = 1;
        public char CharValue { get; } = 'a';
        public int IntValue { get; } = 1;
    }

    public class ReferenceConversionContext
    {
        public string Name { get; } = "n";
        public string? NullName { get; }
        public object Obj { get; } = "o";
        public object? NullObj { get; }
        public int Count { get; } = 3;
        public int? NullableInt { get; } = 5;
        public int? NullInt { get; }
        public IComparable Comparable { get; } = "c";
        public IConvertible Convertible { get; } = "v";
        public IEnumerable<char> Chars { get; } = "ab";
        public System.Collections.IEnumerable Enumerable { get; } = "cd";
        public bool Flag { get; } = true;
        public Shape Shape { get; } = new();
        public Circle Circle { get; } = new();
        public TextSource Text { get; } = new();
        public TextSource? NullText { get; }
        public NumberSource Number { get; } = new();
        public NumberSource? NullNumber { get; }
    }

    public class Shape;

    public sealed class Circle : Shape;

    public sealed class TextSource
    {
        public static implicit operator string(TextSource _) => "text";
    }

    public sealed class NumberSource
    {
        public static implicit operator int(NumberSource _) => 42;
    }

    public class StringAdditionContext
    {
        public string Name { get; } = "n";
        public string? NullName { get; }
        public Title Title { get; } = new("t");
        public Subtitle Subtitle { get; } = new("s");
        public Greeting Greeting { get; } = new("g");
        public Holder<string> Holder { get; } = new("h");
        public Badge Badge { get; } = new("b");
        public Badge? NullableBadge { get; } = new("nb");
        public Note Note { get; } = new("o");
        public Memo Memo { get; } = new("m");
    }

    public class Title(string text)
    {
        public string Text { get; } = text;

        public static Title operator +(Title title, string? suffix) =>
            new(title.Text + suffix);

        public override string ToString() =>
            $"Title({Text})";
    }

    public sealed class Subtitle(string text) : Title(text);

    public sealed class Greeting(string text)
    {
        public string Text { get; } = text;

        public static Greeting operator +(string? prefix, Greeting greeting) =>
            new(prefix + greeting.Text);

        public override string ToString() =>
            $"Greeting({Text})";
    }

    public sealed class Holder<T>(T value)
    {
        public T Value { get; } = value;

        public static Holder<T> operator +(Holder<T> holder, T value) =>
            new(value);

        public override string ToString() =>
            $"Holder({Value})";
    }

    public readonly record struct Badge(string Text)
    {
        public static Badge operator +(Badge badge, string? suffix) =>
            new(badge.Text + suffix);
    }

    public sealed class Note(string text)
    {
        public string Text { get; } = text;

        public static Note operator +(Note note, string? suffix) =>
            new($"{note.Text}, string {suffix}");

        public static Note operator +(Note note, object? suffix) =>
            new($"{note.Text}, object {suffix}");
    }

    public sealed class Memo(string text)
    {
        public string Text { get; } = text;

        public static Memo operator +(Memo memo, object? suffix) =>
            new(memo.Text + suffix);
    }

    public class ClassOperatorContext
    {
        public string Name { get; } = "n";
        public object Obj { get; } = "o";
        public IComparable Comparable { get; } = "c";
        public Title Title { get; } = new("t");
        public Subtitle Subtitle { get; } = new("s");
        public Greeting Greeting { get; } = new("g");
        public Holder<string?> Holder { get; } = new("h");
        public Note Note { get; } = new("o");
        public Memo Memo { get; } = new("m");
        public Overlay Overlay { get; } = new("l");
        public Verdict Verdict { get; } = new("v");
        public Appeal Appeal { get; } = new("a");
        public Banner Banner { get; } = new();
        public Version Release { get; } = new(1, 0);
        public Delegate Callback { get; } = () => { };
        public Action Handler { get; } = () => { };
        public MulticastDelegate Multicast { get; } = () => { };
    }

    public class Layer(string text)
    {
        public string Text { get; } = text;

        public static string operator +(Layer layer, string? suffix) =>
            $"Layer: {layer.Text}{suffix}";
    }

    // Together with the operator of Layer, the operator of Overlay would be ambiguous for the null literal:
    // Overlay is a better conversion target than Layer, but object is worse than string.
    public sealed class Overlay(string text) : Layer(text)
    {
        public static string operator +(Overlay overlay, object? suffix) =>
            $"Overlay: {overlay.Text}{suffix}";
    }

    // The equality operators return a description of the comparison rather than bool, so their result shows
    // whether they are applied.
    public class Verdict(string text)
    {
        public string Text { get; } = text;

        public static string operator ==(Verdict? x, Verdict? y) =>
            $"{x?.Text ?? "null"} == {y?.Text ?? "null"}";

        public static string operator !=(Verdict? x, Verdict? y) =>
            $"{x?.Text ?? "null"} != {y?.Text ?? "null"}";

        public override bool Equals(object? obj) =>
            ReferenceEquals(this, obj);

        public override int GetHashCode() =>
            Text.GetHashCode(StringComparison.Ordinal);
    }

    public sealed class Appeal(string text) : Verdict(text);

    public sealed class Banner
    {
        public static Banner operator +(Banner x, string? y) =>
            x;

        public static Banner operator +(Banner x, Title? y) =>
            x;
    }

    public class DelegateOperatorContext
    {
        public Action First { get; } = new(Tick);
        public Action Second { get; } = new(Tick);
        public Action Other { get; } = new(Tock);
        public Action? Missing { get; }
        public Func<object> ObjectFactory { get; } = new Func<string>(Create);
        public Func<string> StringFactory { get; } = new(Create);
        public Delegate Untyped { get; } = new Action(Tick);
        public MulticastDelegate Multicast { get; } = new Action(Tick);

        private static void Tick() { }

        private static void Tock() { }

        private static string Create() => "s";
    }

    public class InParameterContext
    {
        public Ticket Ticket { get; } = new("t");
        public int Count { get; } = 7;
        public short Small { get; } = 2;
        public string Name { get; } = "n";
        public InIndexer Indexer { get; } = new();
        public InFunc Doubler { get; } = (in int value) => value * 2;
        public InNullableFunc Fallback { get; } = (in int? value) => value ?? -1;
        public RefFunc Increment { get; } = (ref int value) => ++value;
        public OutFunc Reset { get; } = (out int value) => value = 0;

        public static string Describe(in Ticket ticket) => ticket.Code;
        public static long Widen(in long value) => value;
        public static int? Wrap(in int? value) => value;
        public static object Box(in object value) => value;
        public static int WithDefault(in int value = 42) => value;
        public static string Quote(ref readonly Ticket ticket) => $"'{ticket.Code}'";

        // As in C#, the better conversion selects 'in int' over 'long', and a value parameter is better
        // than an 'in' parameter of the same type.
        public static string Pick(in int value) => "in int";
        public static string Pick(long value) => "long";
        public static string PickByValue(in int value) => "in int";
        public static string PickByValue(int value) => "int";

        public static string Bump(ref int value) => "ref int";
        public static string Bump(long value) => "long";
        public static int Clear(out int value) => value = 0;
        public static string Clear(long value) => "long";
        public static int OnlyRef(ref int value) => value;
        public static int OnlyOut(out int value) => value = 0;
    }

    public readonly struct Ticket(string code)
    {
        public string Code { get; } = code;

        public static Ticket operator +(in Ticket x, string y) =>
            new(x.Code + y);
    }

    public class InIndexer
    {
        public int this[in int index] => index * 10;
    }

    public delegate int InFunc(in int value);

    public delegate int InNullableFunc(in int? value);

    public delegate int RefFunc(ref int value);

    public delegate int OutFunc(out int value);

    public class InOperatorContext
    {
        public Rating Rating { get; } = new(3);
        public Rating Rival { get; } = new(5);
        public Rating? NullableRating { get; } = new Rating(4);
        public Scale Scale { get; } = new(2);
        public Remark Remark { get; } = "l";
        public Switch Switch { get; } = new(true);
        public Pair Pair { get; }
        public int Count { get; } = 7;
        public Func<long, long> Twice { get; } = value => value * 2;
    }

    public readonly struct Rating(int points) : IEquatable<Rating>
    {
        public int Points { get; } = points;

        public static Rating operator -(in Rating x, in Rating y) =>
            new(x.Points - y.Points);

        public static Rating operator -(in Rating x) =>
            new(-x.Points);

        public static Rating operator ~(in Rating x) =>
            new(~x.Points);

        public static bool operator !(in Rating x) =>
            x.Points == 0;

        public static bool operator ==(in Rating x, in Rating y) =>
            x.Points == y.Points;

        public static bool operator !=(in Rating x, in Rating y) =>
            x.Points != y.Points;

        public static bool operator <(in Rating x, in Rating y) =>
            x.Points < y.Points;

        public static bool operator >(in Rating x, in Rating y) =>
            x.Points > y.Points;

        public static implicit operator long(in Rating rating) =>
            rating.Points;

        public static explicit operator int(in Rating rating) =>
            rating.Points;

        public bool Equals(Rating other) =>
            Points == other.Points;

        public override bool Equals(object? obj) =>
            obj is Rating other && Equals(other);

        public override int GetHashCode() =>
            Points;
    }

    public class Scale(int factor)
    {
        public int Factor { get; } = factor;

        public static Scale operator *(in Scale x, in int y) =>
            new(x.Factor * y);
    }

    public readonly struct Remark(string? text)
    {
        public string? Text { get; } = text;

        public static implicit operator Remark(in string? text) =>
            new(text);

        public static string operator +(in Remark x, in Remark y) =>
            $"{x.Text ?? "null"}+{y.Text ?? "null"}";
    }

    public readonly struct Switch(bool isOn)
    {
        public static implicit operator bool(in Switch value) =>
            value.IsOn;

        public bool IsOn { get; } = isOn;
    }

    public readonly struct Pair
    {
        public static string operator -(Pair x, Pair y) =>
            "value";

        public static string operator -(in Pair x, in Pair y) =>
            "in";

        public static string operator +(in Pair x, Pair y) =>
            "in, value";

        public static string operator +(Pair x, in Pair y) =>
            "value, in";
    }

    public class ArrayContext
    {
        public int[] Numbers { get; } = [1, 2, 3];
        public int[,] Matrix { get; } = new int[,] { { 1, 2, 3 }, { 4, 5, 6 } };
        public int[,,] Cube { get; } = new int[2, 2, 2];
        public int[][] Jagged { get; } = [[1], [1, 2, 3]];
        public Array Untyped { get; } = new[] { "a", "b" };
        public byte ByteIndex { get; } = 1;
        public long LongIndex { get; } = 1;
        public int? NullableIndex { get; } = 1;
        public ConvertibleToLong ToLongIndex { get; } = new();
        public ConvertibleToUInt ToUIntIndex { get; } = new();
        public ConvertibleToIntAndLong ToIntAndLongIndex { get; } = new();
        public ConvertibleToUIntAndLong ToUIntAndLongIndex { get; } = new();
    }

    public class ConvertibleToLong
    {
        public static implicit operator long(ConvertibleToLong _) => 1;
    }

    public class ConvertibleToUInt
    {
        public static implicit operator uint(ConvertibleToUInt _) => 1;
    }

    public class ConvertibleToIntAndLong
    {
        public static implicit operator int(ConvertibleToIntAndLong _) => 1;
        public static implicit operator long(ConvertibleToIntAndLong _) => 2;
    }

    public class ConvertibleToUIntAndLong
    {
        public static implicit operator uint(ConvertibleToUIntAndLong _) => 1;
        public static implicit operator long(ConvertibleToUIntAndLong _) => 2;
    }

    public class KeywordContext
    {
        public int @true { get; } = 1;
        public int @false { get; } = 2;
        public int @null { get; } = 3;
        public int Value { get; } = 4;
        public KeywordContext Self => this;
    }
}
