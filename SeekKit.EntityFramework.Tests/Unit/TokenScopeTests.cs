namespace SeekKit.EntityFramework.Tests.Unit;

/// <summary>The fingerprint behind <c>WithTokenScope</c>.</summary>
public sealed class TokenScopeTests
{
    [Fact]
    public void NoValues_IsNoScope() => Assert.Null(SeekTokenScope.Compute([]));

    [Fact]
    public void SameValues_SameScope()
        => Assert.Equal(
            SeekTokenScope.Compute([1, "a", null, new[] { 1, 2 }]),
            SeekTokenScope.Compute([1, "a", null, new List<int> { 1, 2 }]));

    public static TheoryData<object?[], object?[]> Different => new()
    {
        { ["ab", "c"], ["a", "bc"] },
        { [null], [""] },
        { [null], [] },
        { [null, "a"], ["a", null] },
        { [new[] { 1, 2 }, 3], [new[] { 1 }, 2, 3] },
        { [true], [false] },
        { [new DateTime(2024, 1, 1).AddTicks(1)], [new DateTime(2024, 1, 1)] },
        { [1], [2] },
        { [DayOfWeek.Monday], [DayOfWeek.Friday] },
    };

    [Theory, MemberData(nameof(Different))]
    public void DifferentValues_DifferentScope(object?[] left, object?[] right)
        => Assert.NotEqual(SeekTokenScope.Compute(left), SeekTokenScope.Compute(right));

    [Fact]
    public void ObjectWithoutAUsefulText_IsRejected()
        => Assert.Throws<ArgumentException>(() => SeekTokenScope.Compute([new object()]));
}
