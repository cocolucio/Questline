using Microsoft.AspNetCore.Components;
using Questline.Infrastructure;

namespace Questline.Components.Shared;

/// <summary>
/// Inherit (@inherits ProgressAwareComponentBase) to re-render when any enrollment's progress changes.
/// Override OnProgressChangedAsync to reload data first. Unsubscribes on dispose.
/// </summary>
public abstract class ProgressAwareComponentBase : ComponentBase, IDisposable
{
    [Inject] private ProgressNotifier Notifier { get; set; } = default!;

    private bool _subscribed;

    // Subscribing here (not in OnInitialized) keeps it working when derived components override lifecycle methods.
    public override Task SetParametersAsync(ParameterView parameters)
    {
        if (!_subscribed)
        {
            Notifier.ProgressChanged += HandleProgressChanged;
            _subscribed = true;
        }
        return base.SetParametersAsync(parameters);
    }

    protected virtual Task OnProgressChangedAsync(int enrollmentId) => Task.CompletedTask;

    private async void HandleProgressChanged(int enrollmentId)
    {
        try
        {
            await InvokeAsync(async () =>
            {
                await OnProgressChangedAsync(enrollmentId);
                StateHasChanged();
            });
        }
        catch (Exception ex)
        {
            await DispatchExceptionAsync(ex);
        }
    }

    public virtual void Dispose() => Notifier.ProgressChanged -= HandleProgressChanged;
}
