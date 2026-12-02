using RoomieSync.Core.Common;
using System.Diagnostics;

namespace RoomieSync.Tests;

public sealed class ExceptionLoggingProxyTests
{
    [Fact]
    public void LogsAndRethrowsSynchronousFailure()
    {
        var syncException = new InvalidOperationException("sync failure");
        Exception? loggedException = null;
        string? loggedContext = null;
        var proxy = ExceptionLoggingProxy<IFailingOperations>.Create(
            new FailingOperations(syncException, null),
            (exception, context) => (loggedException, loggedContext) = (exception, context));

        Exception? thrownException = Record.Exception(proxy.ThrowSynchronously);

        Assert.Equal((syncException, syncException, "IFailingOperations.ThrowSynchronously"),
            (loggedException, thrownException, loggedContext));
    }

    [Fact]
    public async Task LogsAndRethrowsAsynchronousFailure()
    {
        var asyncException = new InvalidOperationException("async failure");
        Exception? loggedException = null;
        string? loggedContext = null;
        var proxy = ExceptionLoggingProxy<IFailingOperations>.Create(
            new FailingOperations(null, asyncException),
            (exception, context) => (loggedException, loggedContext) = (exception, context));

        Exception? thrownException = null;
        try
        {
            await proxy.ThrowAsynchronously();
        }
        catch (Exception ex)
        {
            thrownException = ex;
        }

        Assert.Equal((asyncException, asyncException, "IFailingOperations.ThrowAsynchronously"),
            (loggedException, thrownException, loggedContext));
    }

    [Fact]
    public async Task DoesNotLogDomainOrCancellationFailures()
    {
        Exception? loggedException = null;
        var proxy = ExceptionLoggingProxy<IFailingOperations>.Create(
            new FailingOperations(null, null),
            (exception, _) => loggedException = exception);

        Exception? domainException = null;
        Exception? cancellationException = null;
        try { await proxy.ThrowDomainExceptionAsync(); }
        catch (Exception ex) { domainException = ex; }
        try { await proxy.ThrowCancellationAsync(); }
        catch (Exception ex) { cancellationException = ex; }

        Assert.Equal((typeof(DomainException), typeof(TaskCanceledException), null),
            (domainException?.GetType(), cancellationException?.GetType(), loggedException));
    }

    [Fact]
    public async Task LogsMultipleAsyncFailuresAsAnAggregate()
    {
        Exception? loggedException = null;
        var proxy = ExceptionLoggingProxy<IFailingOperations>.Create(
            new FailingOperations(null, null),
            (exception, _) => loggedException = exception);

        try { await proxy.ThrowMultipleAsynchronously(); }
        catch (Exception) { }

        Assert.Equal(2, ((AggregateException)loggedException!).InnerExceptions.Count);
    }

    [Fact]
    public async Task SuccessfulTaskIsReturnedWithoutLogging()
    {
        Exception? loggedException = null;
        var proxy = ExceptionLoggingProxy<IFailingOperations>.Create(
            new FailingOperations(null, null),
            (exception, _) => loggedException = exception);

        await proxy.SucceedAsynchronously();

        Assert.Null(loggedException);
    }

    [Fact]
    public void MissingInterceptedMethodThrows()
    {
        var proxy = new TestProxy();

        var exception = Record.Exception(proxy.InvokeWithoutMethod);

        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public void NullDecoratorIsRejected()
    {
        var exception = Record.Exception(() => ExceptionLoggingProxy<IFailingOperations>.Create(null!));

        Assert.IsType<ArgumentNullException>(exception);
    }

    [Fact]
    public void TechnicalTraceFallbackIncludesExceptionDetails()
    {
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        Trace.Listeners.Add(listener);
        try
        {
            TechnicalErrorLog.Write(new InvalidOperationException("test failure"));
            listener.Flush();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Contains("test failure", output.ToString());
    }

    [Fact]
    public void ProxyUsesTraceFallbackWhenNoLoggerIsProvided()
    {
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        Trace.Listeners.Add(listener);
        try
        {
            var proxy = ExceptionLoggingProxy<IFailingOperations>.Create(
                new FailingOperations(new InvalidOperationException("fallback failure"), null));
            try { proxy.ThrowSynchronously(); }
            catch (InvalidOperationException) { }
            listener.Flush();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Contains("fallback failure", output.ToString());
    }

    public interface IFailingOperations
    {
        void ThrowSynchronously();
        Task ThrowAsynchronously();
        Task ThrowDomainExceptionAsync();
        Task ThrowCancellationAsync();
        Task ThrowMultipleAsynchronously();
        Task SucceedAsynchronously();
    }

    private sealed class FailingOperations(Exception? syncException, Exception? asyncException) : IFailingOperations
    {
        public void ThrowSynchronously() => throw syncException!;

        public Task ThrowAsynchronously() => Task.FromException(asyncException!);

        public Task ThrowDomainExceptionAsync() => Task.FromException(new DomainException("Invalid input."));

        public Task ThrowCancellationAsync() => Task.FromCanceled(new CancellationToken(canceled: true));

        public Task ThrowMultipleAsynchronously() => Task.WhenAll(
            Task.FromException(new InvalidOperationException("first")),
            Task.FromException(new ArgumentException("second")));

        public Task SucceedAsynchronously() => Task.CompletedTask;
    }

    private sealed class TestProxy : ExceptionLoggingProxy<IFailingOperations>
    {
        public object? InvokeWithoutMethod() => Invoke(null, null);
    }
}
