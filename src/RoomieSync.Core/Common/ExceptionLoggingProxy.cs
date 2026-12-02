using System.Diagnostics;
using System.Reflection;

namespace RoomieSync.Core.Common;

public static class TechnicalErrorLog
{
    public static void Write(Exception exception, string? context = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        // Fallback for hosts without ILogger; application DI supplies a logger callback to the proxy.
        Trace.TraceError("{0}{1}{2}", context is null ? string.Empty : context + ": ", exception, Environment.NewLine);
    }
}

public class ExceptionLoggingProxy<T> : DispatchProxy where T : class
{
    private T _decorated = null!;
    private Action<Exception, string> _logException = null!;

    public static T Create(T decorated, Action<Exception, string>? logException = null)
    {
        ArgumentNullException.ThrowIfNull(decorated);
        var proxy = DispatchProxy.Create<T, ExceptionLoggingProxy<T>>();
        var exceptionProxy = (ExceptionLoggingProxy<T>)(object)proxy;
        exceptionProxy._decorated = decorated;
        exceptionProxy._logException = logException ?? TechnicalErrorLog.Write;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            throw new InvalidOperationException("The intercepted method is unavailable.");

        try
        {
            var result = targetMethod.Invoke(_decorated, args);
            if (result is Task task)
            {
                _ = task.ContinueWith(
                    completed => LogTaskFailure(completed, targetMethod.Name),
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            return result;
        }
        catch (Exception ex)
        {
            var exception = ex is TargetInvocationException { InnerException: not null } invocation
                ? invocation.InnerException!
                : ex;
            if (exception is not DomainException and not OperationCanceledException)
                _logException(exception, $"{typeof(T).Name}.{targetMethod.Name}");
            throw exception;
        }
    }

    private void LogTaskFailure(Task task, string methodName)
    {
        var technicalExceptions = task.Exception!.Flatten().InnerExceptions
            .Where(inner => inner is not DomainException and not OperationCanceledException)
            .ToArray();
        if (technicalExceptions.Length == 1)
            _logException(technicalExceptions[0], $"{typeof(T).Name}.{methodName}");
        else if (technicalExceptions.Length > 1)
            _logException(new AggregateException(technicalExceptions), $"{typeof(T).Name}.{methodName}");
    }

}
