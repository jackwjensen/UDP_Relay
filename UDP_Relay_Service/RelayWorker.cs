using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UDP_Relay_Core;

namespace UDP_Relay_Service;

/// <summary>
/// Hosts the bidirectional UDP relay as a background service: reads the XML settings,
/// starts the two one-way relay tasks, and stops them again on shutdown.
/// </summary>
public class RelayWorker : BackgroundService
{
    public RelayWorker(ILogger<RelayWorker> logger)
    {
        // Route UDP_Relay_Core's static logger into the host's logging pipeline
        // (file + Event Log). The service has no console, so WriteToConsole stays off.
        Logger.AddLogger(logger);
    }

    private UDP_Relay? _relay;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            string settingsPath = Path.Combine(AppContext.BaseDirectory, "Settings_UDP_Relay_Service.xml");
            Logger.Log("UDP Relay Service starting");
            RelaySettings settings = RelaySettings.Load(settingsPath, "UDP_Relay_Service");
            foreach (string warning in settings.Warnings)
            {
                Logger.LogWarning(warning);
            }

            _relay = new UDP_Relay();
            // A dead direction must not leave a service that looks healthy but relays one way only.
            // Microsoft's Worker Service guidance: the SCM recovery actions (set by ServiceInstall.bat)
            // only fire when the process ends with a non-zero exit code, so terminate with one.
            _relay.RelayFaulted += (_, e) =>
            {
                Logger.Log($"Relay direction {e.LocalEndPoint} -> {e.RelayEndPoint} failed; exiting so the service is restarted.", e.Exception);
                Environment.Exit(1);
            };
            settings.StartRelaying(_relay); // device -> remote server, and server reply -> device
            Logger.Log("UDP Relay Service started");
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            throw; // surface startup failure so the host stops the service
        }

        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        Logger.LogTrace("UDP Relay Service stopping");
        if (_relay != null)
        {
            _relay.StopRelaying();
            Logger.Log("UDP Relay Service stopped");
            _relay.Dispose();
        }
        await base.StopAsync(cancellationToken);
    }
}
