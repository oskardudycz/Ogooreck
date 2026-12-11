using System.Reflection;

namespace Ogooreck.API;

/// <summary>Records the arguments of the calls an app makes to one of its services, without changing the service or the app.</summary>
/// <example>
/// <code>
/// var recorded = CallRecorder.Wrap(inner, "Send", args =&gt; sent.Add(args));
/// </code>
/// </example>
public static class CallRecorder
{
    /// <summary>
    /// Returns a proxy that forwards every call to <paramref name="inner"/> and calls <paramref name="record"/> with the arguments of each successful call of <paramref name="method"/>, in the order the calls were made.
    /// For a method that returns a <see cref="Task"/>, <c>Task&lt;T&gt;</c>, <see cref="ValueTask"/> or <c>ValueTask&lt;T&gt;</c>, a call succeeds when its task completes successfully, and the caller awaits the same task once.
    /// A call that succeeds before an earlier one is recorded once the earlier one succeeds or fails.
    /// A failing call records nothing and rethrows the original exception, not a <see cref="TargetInvocationException"/>. <typeparamref name="TService"/> must be an interface.
    /// </summary>
    /// <example>
    /// <code>
    /// services.Decorate&lt;IProducer&lt;string, string&gt;&gt;(inner =&gt;
    ///     CallRecorder.Wrap(inner, nameof(IProducer&lt;string, string&gt;.ProduceAsync), args =&gt; Published.Add(args)))
    /// </code>
    /// </example>
    public static TService Wrap<TService>(TService inner, string method, Action<object?[]> record)
        where TService : class =>
        Wrap(inner, method, record, new CallOrder());

    /// <summary>
    /// Returns a proxy like <see cref="Wrap{TService}(TService, string, Action{object[]})"/> that records in <paramref name="order"/>,
    /// so the calls of every service wrapped with the same <paramref name="order"/> are recorded in the order the app made them, within each trace when the order reads one, see <see cref="CallOrder(Func{object[], string})"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var order = new CallOrder();
    /// var channel = CallRecorder.Wrap(inner, nameof(IChannel.BasicPublishAsync), Record, order);
    /// </code>
    /// </example>
    public static TService Wrap<TService>(TService inner, string method, Action<object?[]> record, CallOrder order)
        where TService : class =>
        WrapCore(inner, method, record, order, null);

    /// <summary>
    /// Returns a proxy like <see cref="Wrap{TService}(TService, string, Action{object[]}, CallOrder)"/> that reads each call's W3C <c>traceparent</c> with <paramref name="traceparentOf"/>,
    /// so services wrapped with different header settings or signatures can still share one <paramref name="order"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var channel = CallRecorder.Wrap(inner, nameof(IChannel.BasicPublishAsync), Record, order,
    ///     arguments =&gt; HeaderOf((IReadOnlyBasicProperties)arguments[3]!, headers.Traceparent));
    /// </code>
    /// </example>
    public static TService Wrap<TService>(TService inner, string method, Action<object?[]> record, CallOrder order,
        Func<object?[], string?> traceparentOf)
        where TService : class =>
        WrapCore(inner, method, record, order, traceparentOf);

    private static TService WrapCore<TService>(TService inner, string method, Action<object?[]> record, CallOrder order,
        Func<object?[], string?>? traceparentOf)
        where TService : class
    {
        var proxy = DispatchProxy.Create<TService, RecordingProxy<TService>>();
        ((RecordingProxy<TService>)(object)proxy).Initialize(inner, method, record, order, traceparentOf);
        return proxy;
    }

    private class RecordingProxy<TService>: DispatchProxy where TService : class
    {
        private TService inner = null!;
        private string method = null!;
        private Action<object?[]> record = null!;
        private CallOrder order = null!;
        private Func<object?[], string?>? traceparentOf;

        public void Initialize(TService inner, string method, Action<object?[]> record, CallOrder order,
            Func<object?[], string?>? traceparentOf)
        {
            this.inner = inner;
            this.method = method;
            this.record = record;
            this.order = order;
            this.traceparentOf = traceparentOf;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var called = targetMethod!;
            if (called.Name != method)
                return called.Invoke(inner, BindingFlags.DoNotWrapExceptions, null, args, null);

            var arguments = args!;
            var call = order.Called(record, arguments, traceparentOf);
            object? result;
            try
            {
                result = called.Invoke(inner, BindingFlags.DoNotWrapExceptions, null, arguments, null);
            }
            catch
            {
                order.Failed(call);
                throw;
            }

            var returned = called.ReturnType;
            var shape = returned.IsGenericType ? returned.GetGenericTypeDefinition() : returned;
            if (shape == typeof(Task))
                return Settled((Task)result!, call, arguments);
            if (shape == typeof(ValueTask))
                return new ValueTask(Settled(((ValueTask)result!).AsTask(), call, arguments));
            if (shape == typeof(Task<>))
                return Generic(nameof(AfterTaskOf), returned, result, call, arguments);
            if (shape == typeof(ValueTask<>))
                return Generic(nameof(AfterValueTaskOf), returned, result, call, arguments);

            order.Succeeded(call, arguments);
            return result;
        }

        private object? Generic(string name, Type returned, object? result, CallOrder.Call call, object?[] arguments) =>
            GetType().BaseType!
                .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .MakeGenericMethod(returned.GetGenericArguments()[0])
                .Invoke(this, [result, call, arguments]);

        private async Task Settled(Task task, CallOrder.Call call, object?[] arguments)
        {
            try
            {
                await task;
            }
            catch
            {
                order.Failed(call);
                throw;
            }

            order.Succeeded(call, arguments);
        }

        private async Task<T> AfterTaskOf<T>(Task<T> task, CallOrder.Call call, object?[] arguments)
        {
            await Settled(task, call, arguments);
            return task.Result;
        }

        private ValueTask<T> AfterValueTaskOf<T>(ValueTask<T> task, CallOrder.Call call, object?[] arguments) =>
            new(AfterTaskOf(task.AsTask(), call, arguments));
    }
}
