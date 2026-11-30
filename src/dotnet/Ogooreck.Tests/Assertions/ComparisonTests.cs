using Ogooreck.Assertions;
using Ogooreck.BusinessLogic;
using Xunit;

namespace Ogooreck.Tests.Assertions;

public class ComparisonTests
{
    private static ThenDeciderSpecificationBuilder<object, T> Result<T>(T state, params object[] events) =>
        new(new Lazy<TestResult<T, object>>(() => new(state, events)));

    [Fact]
    public void ComparingEvents_RequiresTheirOrderButNotTheOrderOfNestedLists()
    {
        var result = Result(0, new Event("first", [1, 2]), new Event("second", [3]));
        result.Then(new Event("first", [2, 1]), new Event("second", [3]));
        var error = Assert.Throws<AssertionException>(() =>
            result.Then(new Event("second", [3]), new Event("first", [1, 2])));
        Assert.Contains("Event", error.Message);
        Assert.Contains("$[0].Name", error.Message);
    }

    [Fact]
    public void ComparingEvents_RequiresTheSameCountAndDuplicatePositions()
    {
        Result(0).Then(Array.Empty<object>());
        var result = Result(0, new Event("a", []), new Event("a", []), new Event("b", []));
        Assert.Throws<AssertionException>(() => result.Then(new Event("a", []), new Event("b", [])));
        Assert.Throws<AssertionException>(() => result.Then(new Event("a", []), new Event("a", []), new Event("b", []), new Event("c", [])));
        Assert.Throws<AssertionException>(() => result.Then(new Event("a", []), new Event("b", []), new Event("a", [])));
        Assert.Throws<AssertionException>(() => Result(0).Then(new Event("a", [])));
    }

    [Fact]
    public void ComparingState_IgnoresTheOrderOfLists()
    {
        Result(new[] { 1, 1, 2 }).Then(new[] { 2, 1, 1 });
        Assert.Throws<AssertionException>(() => Result(new[] { 1, 1, 2 }).Then(new[] { 2, 2, 1 }));
        Assert.Throws<AssertionException>(() => Result(0, new Event("a", [1, 1, 2])).Then(new Event("a", [1, 2, 2])));
    }

    [Fact]
    public void ComparingThroughADeclaredType_ChecksOnlyItsMembers()
    {
        Base actual = new Derived { Id = 1, Detail = "actual" };
        Base expected = new Derived { Id = 1, Detail = "expected" };
        Result(actual).Then(expected);
        Assert.Throws<AssertionException>(() => Result<object>(actual).Then((object)expected));
    }

    [Fact]
    public void ExpectingAnExceptionThatIsNotThrown_FailsAndAssertionFailuresPropagate()
    {
        Assert.IsAssignableFrom<InvalidOperationException>(
            Assert.Throws<AssertionException>(() => Result(1).ThenThrows<InvalidOperationException>()));
        var thrown = new InvalidOperationException("expected");
        var result = new ThenDeciderSpecificationBuilder<object, int>(new(() => throw thrown));
        result.ThenThrows<InvalidOperationException>(e => Assert.Same(thrown, e));
        Assert.Throws<InvalidOperationException>(() => result.ThenThrows<ArgumentException>());
        Assert.Throws<ApplicationException>(() => result.ThenThrows<InvalidOperationException>(_ => throw new ApplicationException()));
    }

    [Fact]
    public void ComparingInOrderedMode_RequiresTheOrderOfNestedLists()
    {
        var actual = new { Cart = new { Lines = new[] { new Line("a"), new Line("b") } } };
        var expected = new { Cart = new { Lines = new[] { new Line("b"), new Line("a") } } };

        StructuralComparison.AssertEquivalent(actual, expected, "Cart");
        var error = Assert.Throws<AssertionException>(() =>
            StructuralComparison.AssertEquivalentWithEveryCollectionInOrder(actual, expected, "Cart"));
        Assert.Contains("$.Cart.Lines[0].Sku", error.Message);
    }

    [Fact]
    public void ComparingListsOfAnotherLengthInOrderedMode_Fails()
    {
        var error = Assert.Throws<AssertionException>(() => StructuralComparison.AssertEquivalentWithEveryCollectionInOrder(
            new { Lines = new[] { new Line("a"), new Line("b") } },
            new { Lines = new[] { new Line("a"), new Line("b"), new Line("c") } },
            "Cart"));
        Assert.Contains("$.Lines: expected 3 items, but found 2", error.Message);
    }

    public record Line(string Sku);
    public record Event(string Name, int[] Values);
    public class Base { public int Id { get; init; } }
    public class Derived: Base { public string? Detail { get; init; } }
}
