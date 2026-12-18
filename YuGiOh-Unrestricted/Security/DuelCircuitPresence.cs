using Microsoft.AspNetCore.Components.Server.Circuits;

namespace YuGiOh_Unrestricted.Security;

public sealed class DuelCircuitPresence(ILogger<DuelCircuitPresence> logger) : CircuitHandler
{
    public bool IsConnected { get; private set; }
    public event Func<bool, Task>? Changed;

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken) => SetAsync(true);
    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken) => SetAsync(false);
    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken) => SetAsync(false);

    private Task SetAsync(bool connected)
    {
        if (IsConnected == connected) return Task.CompletedTask;
        IsConnected = connected;
        return NotifyAsync(connected);
    }

    private async Task NotifyAsync(bool connected)
    {
        if (Changed is not { } handlers) return;
        foreach (var handler in handlers.GetInvocationList().Cast<Func<bool, Task>>())
        {
            try { await handler(connected); }
            catch (Exception error) { logger.LogWarning(error, "The duel page could not update its circuit presence."); }
        }
    }
}
