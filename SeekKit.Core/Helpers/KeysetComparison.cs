namespace SeekKit.Core.Helpers;

/// <summary>
/// Builds <c>column &gt; value</c>, <c>column &lt; value</c> and <c>column == value</c> for any
/// sort key type — including those C# has no such operator for: <c>bool</c>, enums,
/// strongly-typed ids, <c>byte[]</c> (and <c>Guid</c> before .NET 7).
/// </summary>
/// <remarks>
/// For those, the expression node is given a comparison method of our own. LINQ providers
/// translate the node by its kind (<see cref="ExpressionType.GreaterThan"/>, …) and never look
/// at the method, so the database compares the <b>stored</b> values, exactly as its
/// <c>ORDER BY</c> does. Converting to a comparable type instead (<c>(int)x.Status</c>) would
/// not be equivalent: an enum stored as text is ordered as text.
/// </remarks>
internal static class KeysetComparison
{
    private static readonly ConcurrentDictionary<Type, Methods> Cache = new();

    public static Expression Compare(Expression left, Expression right, bool greaterThan)
    {
        var methods = MethodsFor(left.Type);

        return greaterThan
            ? Expression.GreaterThan(left, right, liftToNull: false, methods.GreaterThan)
            : Expression.LessThan(left, right, liftToNull: false, methods.LessThan);
    }

    public static Expression Equal(Expression left, Expression right)
        => Expression.Equal(left, right, liftToNull: false, MethodsFor(left.Type).AreEqual);

    private static Methods MethodsFor(Type type)
        => Cache.GetOrAdd(Nullable.GetUnderlyingType(type) ?? type, static t =>
        {
            var order = typeof(Order<>).MakeGenericType(t);
            bool ordered = IsNumeric(t) || HasOperator(t, "op_GreaterThan");
            bool equatable = !t.IsValueType || t.IsPrimitive || t.IsEnum || HasOperator(t, "op_Equality");

            // null: the node's built-in (or the type's own) operator is used.
            return new Methods(
                ordered   ? null : order.GetMethod(nameof(Order<int>.GreaterThan)),
                ordered   ? null : order.GetMethod(nameof(Order<int>.LessThan)),
                equatable ? null : order.GetMethod(nameof(Order<int>.AreEqual)));
        });

    private static bool IsNumeric(Type type)
        => !type.IsEnum && Type.GetTypeCode(type) is >= TypeCode.Char and <= TypeCode.Decimal;

    private static bool HasOperator(Type type, string name)
        => type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, [type, type], null) is not null;

    private sealed record Methods(MethodInfo? GreaterThan, MethodInfo? LessThan, MethodInfo? AreEqual);

    /// <summary>What the comparison means when a query runs in memory (LINQ to Objects).</summary>
    private static class Order<TKey>
    {
        public static bool GreaterThan(TKey left, TKey right) => Compare(left, right) > 0;

        public static bool LessThan(TKey left, TKey right) => Compare(left, right) < 0;

        public static bool AreEqual(TKey left, TKey right) => EqualityComparer<TKey>.Default.Equals(left, right);

        private static int Compare(TKey left, TKey right)
            => left is byte[] a && right is byte[] b
                ? a.AsSpan().SequenceCompareTo(b)
                : Comparer<TKey>.Default.Compare(left, right);
    }
}
