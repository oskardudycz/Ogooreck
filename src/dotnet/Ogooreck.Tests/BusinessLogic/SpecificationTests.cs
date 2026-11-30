using Ogooreck.Assertions;
using Ogooreck.BusinessLogic;
using Xunit;

namespace Ogooreck.Tests.BusinessLogic;

public class SpecificationTests
{
    public record Counter(int Value);

    public record Increment(int By);

    public record Incremented(int By);

    private static Counter Evolve(Counter counter, Incremented incremented) => counter with { Value = counter.Value + incremented.By };

    private static Counter EvolveUntyped(Counter counter, object @event) => Evolve(counter, (Incremented)@event);

    private static Incremented IncrementedBy(Increment command, Counter counter) => new(command.By);

    private static Incremented[] IncrementedTwiceBy(Increment command, Counter counter) => [new(command.By), new(command.By)];

    private static DecideResult<Incremented, Counter> IncrementedWithState(Increment command, Counter counter) =>
        DecideResult.For(new Counter(counter.Value + command.By), new Incremented(command.By));

    [Fact]
    public void TestingADecider_RunsItsDecideAndEvolveFunctions()
    {
        var decider = Decider.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(10));

        Specification.For(decider)
            .Given()
            .When(new Increment(2))
            .Then(new Incremented(2))
            .Then(new Counter(12));
    }

    [Fact]
    public void TestingADecideFunctionReturningAResult_TakesTheStateFromIt()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedWithState, null, () => new Counter(1))
            .Given()
            .When(new Increment(2))
            .Then(new Counter(3));
    }

    [Fact]
    public void TestingADecideFunctionReturningOneEvent_EvolvesTheStateFromTheInitialStateFunction()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(5))
            .Given()
            .When(new Increment(2), new Increment(3))
            .Then(new Incremented(2), new Incremented(3))
            .Then(new Counter(10));
    }

    [Fact]
    public void TestingADecideFunctionReturningOneEvent_EvolvesTheStateFromTheInitialState()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, new Counter(5))
            .Given()
            .When(new Increment(2))
            .Then(new Counter(7));
    }

    [Fact]
    public void TestingADecideFunctionReturningOneEventWithoutAnInitialState_StartsFromTheDefaultState()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, (Counter?)null)
            .Given()
            .When(new Increment(2))
            .Then(new Counter(2));
    }

    [Fact]
    public void TestingADecideFunctionReturningEvents_EvolvesTheStateFromTheInitialStateFunction()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedTwiceBy, Evolve, () => new Counter(1))
            .Given()
            .When(new Increment(2))
            .Then(new Incremented(2), new Incremented(2))
            .Then(new Counter(5));
    }

    [Fact]
    public void TestingADecideFunctionReturningEvents_EvolvesTheStateFromTheInitialState()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedTwiceBy, Evolve, new Counter(1))
            .Given()
            .When(new Increment(2))
            .Then(new Counter(5));
    }

    [Fact]
    public void TestingADecideFunctionReturningEventsWithoutAnInitialState_StartsFromTheDefaultState()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedTwiceBy, Evolve, (Counter?)null)
            .Given()
            .When(new Increment(2))
            .Then(new Counter(4));
    }

    [Fact]
    public void TestingAnUntypedDecideFunctionReturningOneEvent_ComparesTheNewEvent()
    {
        Specification.For<Counter>((command, counter) => new Incremented(((Increment)command).By), EvolveUntyped, () => new Counter(0))
            .Given()
            .When(new Increment(3))
            .Then(new Incremented(3))
            .Then(new Counter(3));
    }

    [Fact]
    public void TestingAnUntypedDecideFunctionReturningEvents_ComparesTheNewEvents()
    {
        Specification.For<Counter>(
                (object command, Counter counter) => new object[] { new Incremented(1), new Incremented(2) },
                EvolveUntyped,
                () => new Counter(0))
            .Given()
            .When(new Increment(0))
            .Then(new Incremented(1), new Incremented(2))
            .Then(new Counter(3));
    }

    [Fact]
    public void TestingAnUntypedDecideFunctionReturningAResult_ComparesTheNewState()
    {
        Specification.For<Counter>(
                (object command, Counter counter) =>
                    DecideResult.For(new Counter(counter.Value + ((Increment)command).By)),
                null,
                () => new Counter(4))
            .Given()
            .When(new Increment(3))
            .Then(new Counter(7));
    }

    [Fact]
    public void DecidingUntypedEvents_GivesTheEventsWithoutAState()
    {
        Specification.For<Counter>(
                (object command, Counter counter) => DecideResult.For<Counter>(new Incremented(2)),
                EvolveUntyped,
                () => new Counter(0))
            .Given()
            .When(new Increment(0))
            .Then(new Incremented(2))
            .Then(new Counter(2));
    }

    [Fact]
    public void TestingWithoutAnEvolveFunction_KeepsTheStateWhenEventsAreProduced()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedBy, null, () => new Counter(5))
            .Given()
            .When(new Increment(2))
            .Then(new Incremented(2))
            .Then(new Counter(5));
    }

    [Fact]
    public void CheckingTheEventsWithYourOwnAssertion_RunsIt()
    {
        var result = Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(0))
            .Given()
            .When(new Increment(2));

        var checkedEvents = 0;
        result.Then(events => checkedEvents = events.Length, events => checkedEvents += events.Length);

        Assert.Equal(2, checkedEvents);
    }

    [Fact]
    public void CheckingTheStateWithYourOwnAssertion_RunsIt()
    {
        var result = Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(0))
            .Given()
            .When(new Increment(2));

        var observed = new List<int>();
        result.Then((Action<Counter>)(counter => observed.Add(counter.Value)), counter => observed.Add(counter.Value * 10));

        Assert.Equal([2, 20], observed);
    }

    [Fact]
    public void CheckingTheStateAndTheEventsTogether_RunsTheAssertionOnBoth()
    {
        var result = Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(0))
            .Given()
            .When(new Increment(2));

        var observed = new List<string>();
        result.Then((Action<Counter, Incremented[]>)((counter, events) => observed.Add($"{counter.Value}:{events.Length}")));

        Assert.Equal(["2:1"], observed);
    }

    [Fact]
    public void GivingEvents_EvolvesTheInitialStateFromThem()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(1))
            .Given(new Incremented(2), new Incremented(3))
            .When(new Increment(4))
            .Then(new Counter(10));
    }

    [Fact]
    public void GivingAState_StartsFromIt()
    {
        Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(1))
            .Given(new Counter(20))
            .When(new Increment(4))
            .Then(new Counter(24));
    }

    [Fact]
    public void GivingAStateFunction_StartsFromWhatItReturnsWhenTheWhenStepRuns()
    {
        var start = 1;
        var result = Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(0))
            .Given(() => new Counter(start))
            .When(new Increment(4));

        start = 100;

        result.Then(new Counter(104));
    }

    [Fact]
    public void ExpectingAnExceptionWhenNoneIsThrown_Fails()
    {
        var result = Specification.For<Increment, Incremented, Counter>(IncrementedBy, Evolve, () => new Counter(0))
            .Given()
            .When(new Increment(1));

        var error = Assert.Throws<AssertionException>(() => result.ThenThrows<InvalidOperationException>());

        Assert.Equal("Expected InvalidOperationException, but no exception was thrown.", error.Message);
    }

    [Fact]
    public void ExpectingAnException_PassesItToYourAssertion()
    {
        var result = Specification.For<Increment, Incremented, Counter>(
                (Func<Increment, Counter, Incremented>)((command, counter) => throw new InvalidOperationException("closed")), Evolve, () => new Counter(0))
            .Given()
            .When(new Increment(1));

        string? message = null;
        result.ThenThrows<InvalidOperationException>(exception => message = exception.Message);

        Assert.Equal("closed", message);
    }

    [Fact]
    public void TestingAHandlerWithADecideFunction_RunsItAgainstTheState()
    {
        Specification.For<Incremented, Counter>(
                (handler, counter) => handler(counter),
                Evolve,
                () => new Counter(1))
            .Given()
            .When(counter => new Incremented(counter.Value + 1))
            .Then(new Incremented(2))
            .Then(new Counter(3));
    }

    [Fact]
    public void TestingAHandlerOfUntypedEvents_RunsItAgainstTheState()
    {
        Specification.For<Counter>(
                (handler, counter) => handler(counter),
                EvolveUntyped,
                () => new Counter(1))
            .Given()
            .When(counter => new Incremented(counter.Value + 1))
            .Then(new Incremented(2))
            .Then(new Counter(3));
    }

    [Fact]
    public void TestingWithTypedEventsOnly_EvolvesTheStateFromWhatTheWhenStepReturns()
    {
        Specification.For<Incremented, Counter>(Evolve, () => new Counter(1))
            .Given(new Counter(5))
            .When(() => new Incremented(2))
            .Then(new Counter(7));
    }

    [Fact]
    public void TestingWithUntypedEventsOnly_EvolvesTheStateFromWhatTheWhenStepReturns()
    {
        Specification.For<Counter>(EvolveUntyped, () => new Counter(1))
            .Given(new Counter(5))
            .When(() => new Incremented(2))
            .Then(new Counter(7));
    }

    [Fact]
    public void TestingAStateBasedHandler_TakesTheStateTheWhenStepReturns()
    {
        Specification.For<Counter>()
            .Given(new Counter(5))
            .When(counter => counter with { Value = counter.Value + 2 })
            .Then(new Counter(7));
    }

    public static IEnumerable<object[]> WhenFunctions()
    {
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Func<Counter, Counter>)(counter => counter with { Value = counter.Value + 1 })).Then(new Counter(2)))];
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Func<Counter, Incremented>)(counter => new Incremented(counter.Value))).Then(new Incremented(1)))];
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Func<Counter, Incremented[]>)(counter => [new Incremented(counter.Value), new Incremented(2)])).Then(new Incremented(1), new Incremented(2)))];
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Func<Counter>)(() => new Counter(9))).Then(new Counter(9)))];
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Func<Incremented[]>)(() => [new Incremented(1), new Incremented(2)])).Then(new Counter(4)))];
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Func<Incremented>)(() => new Incremented(3))).Then(new Counter(4)))];
        yield return [(Func<HandlerSpecification<Incremented, Counter>, object>)(spec =>
            spec.Given(new Counter(1)).When((Action<Counter>)(counter => Assert.Equal(1, counter.Value))).Then(new Counter(1)))];
    }

    [Theory]
    [MemberData(nameof(WhenFunctions))]
    public void RunningEachKindOfWhenFunction_RunsItAgainstTheGivenState(Func<HandlerSpecification<Incremented, Counter>, object> scenario) =>
        scenario(Specification.For<Incremented, Counter>(Evolve));

    [Fact]
    public void GivingNoEventsAndNoStateFunction_StartsFromTheStateTypesDefault()
    {
        Specification.For<Incremented, Counter>(Evolve)
            .Given()
            .When(() => new Incremented(2))
            .Then(new Counter(2));
    }

    [Fact]
    public void StartingAStringState_StartsEmpty()
    {
        Specification.For<string>(
                (command, state) => $"{state}{command}",
                (state, @event) => (string)@event,
                null)
            .Given()
            .When("a")
            .Then("a");
    }

    [Fact]
    public void StartingAValueTypeState_StartsFromItsDefault()
    {
        Specification.For<int>(
                (object command, int state) => DecideResult.For(state + (int)command),
                null,
                null)
            .Given()
            .When(3)
            .Then(3);
    }

    public sealed class WithPrivateConstructor
    {
        private WithPrivateConstructor() => Value = 7;

        public int Value { get; }
    }

    [Fact]
    public void StartingAClassStateWithAPrivateConstructor_CreatesItThroughIt()
    {
        Specification.For<WithPrivateConstructor>(
                (command, state) => state.Value,
                (state, @event) => state,
                null)
            .Given()
            .When("anything")
            .Then(7);
    }
}
