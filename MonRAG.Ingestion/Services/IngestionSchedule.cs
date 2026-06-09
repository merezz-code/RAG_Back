using MonRAG.Ingestion.Models;
namespace MonRAG.Ingestion.Services;

/// <summary>
/// BackgroundService qui tourne en arrière-plan et déclenche le delta check
/// pour toutes les sources URL dont NextCheckAt est dépassé.
///
/// Cycle : toutes les <PollingIntervalSeconds> secondes (défaut : 60s).
/// Chaque source a sa propre fréquence (CheckIntervalHours).
/// 
/// Le scheduler NE touche PAS à l'ingestion de documents (PDF/uploads).
/// </summary>
public class IngestionScheduler : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<IngestionScheduler> _logger;

    /// <summary>
    /// Fréquence à laquelle le scheduler vérifie s'il y a des sources à traiter.
    /// Configurable via appsettings "UrlIngestion:PollingIntervalSeconds".
    /// </summary>
    private readonly TimeSpan _pollingInterval;

    public IngestionScheduler(
        IServiceScopeFactory scopeFactory,
        ILogger<IngestionScheduler> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var seconds = configuration.GetValue<int>("UrlIngestion:PollingIntervalSeconds", 60);
        _pollingInterval = TimeSpan.FromSeconds(seconds);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "🕐 IngestionScheduler démarré — polling toutes les {Interval}s",
            _pollingInterval.TotalSeconds);

        // Petite pause au démarrage pour laisser la DB migrer
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunCycleAsync(stoppingToken);
            await Task.Delay(_pollingInterval, stoppingToken);
        }

        _logger.LogInformation("🛑 IngestionScheduler arrêté.");
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        // Scope par cycle pour éviter les DbContext à longue durée de vie
        await using var scope = _scopeFactory.CreateAsyncScope();
        var urlService = scope.ServiceProvider.GetRequiredService<IUrlIngestionService>();

        List<IngestionSource> dueSources;

        try
        {
            dueSources = await urlService.GetDueSourcesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erreur lors de la récupération des sources dues");
            return;
        }

        if (dueSources.Count == 0)
        {
            _logger.LogDebug("Aucune source URL due au {Time:HH:mm:ss}", DateTime.UtcNow);
            return;
        }

        _logger.LogInformation(
            "📋 {Count} source(s) URL à vérifier au {Time:HH:mm:ss} UTC",
            dueSources.Count, DateTime.UtcNow);

        // Traitement séquentiel pour ne pas saturer les APIs Python / Azure OpenAI
        // Passe en parallèle limité si le volume augmente
        foreach (var source in dueSources)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var reindexed = await urlService.CheckAndUpdateAsync(source, ct);

                if (reindexed)
                    _logger.LogInformation("✅ Re-indexé : {Url}", source.Url);
                else
                    _logger.LogDebug("⏭️ Skipped (inchangé) : {Url}", source.Url);
            }
            catch (Exception ex)
            {
                // Ne bloque pas les autres sources en cas d'erreur isolée
                _logger.LogError(ex, "❌ Erreur scheduler pour {Url}", source.Url);
            }

            // Petite pause entre sources pour éviter le rate-limiting Azure
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }

        _logger.LogInformation("🏁 Cycle scheduler terminé — {Count} source(s) traitées", dueSources.Count);
    }
}