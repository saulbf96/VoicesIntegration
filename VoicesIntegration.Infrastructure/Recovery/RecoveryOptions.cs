using System.ComponentModel.DataAnnotations;

namespace VoicesIntegration.Infrastructure.Recovery;

public sealed class RecoveryOptions
{
    public const string SectionName = "Recovery";

    // Reportes subidos en /recuperar (se borran solos al terminar o vencer)
    public string Path { get; init; } = @"E:\Logs_Apps\VoicesIntegration\recuperacion";

    [Range(1, 20)]
    public int MaxFileGb { get; init; } = 6;

    [Range(1, 720)]
    public int ReviewedExpireHours { get; init; } = 48;
}
