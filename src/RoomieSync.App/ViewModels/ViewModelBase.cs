using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RoomieSync.App.Logging;
using RoomieSync.App.Services;
using RoomieSync.Core.Common;

namespace RoomieSync.App.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    public const string UnexpectedErrorMessage = "The operation could not be completed for technical reasons. Please try again later.";

    [ObservableProperty]
    private bool _isBusy;

    private ILogger? _logger;

    protected ILogger Logger => _logger ??= AppLogging.CreateLogger(GetType());

    
    protected async Task RunAsync(Func<Task> action, IToastService? toast = null)
    {
        try
        {
            IsBusy = true;
            await action();
        }
        catch (DomainException ex)
        {
            Logger.LogWarning("Operation rejected: {Reason}", ex.Message);
            toast?.Show(ex.Message, ToastKind.Error);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unexpected error in {ViewModel}", GetType().Name);
            toast?.Show(UnexpectedErrorMessage, ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }
}


public abstract class PageViewModel : ViewModelBase
{
    
    public abstract string TitleKey { get; }

    
    public virtual string CaptionKey => "S.Common.Empty";

    
    public abstract NavSection Section { get; }

    public abstract Task LoadAsync(object? parameter);
}

public enum NavSection { Dashboard, Expenses, Settlements, Chores, Reports, Settings }
