namespace WuFallback.Core;

/// <summary>Ein gefundenes Update (schlanke Hülle um das COM-Objekt IUpdate).</summary>
public sealed class UpdateItem
{
    public string Title { get; init; } = "";
    public string Kb { get; init; } = "";
    public long Size { get; init; }
    public bool IsDriver { get; init; }
    public bool IsUpgrade { get; init; }
    public bool IsDefenderDefinition { get; init; }
    public bool IsDownloaded { get; init; }

    /// <summary>Das zugrunde liegende IUpdate-COM-Objekt (spät gebunden über dynamic).</summary>
    internal object Com { get; init; } = null!;

    public string SizeText => Size <= 0 ? "" : Size >= 1_048_576 ? $"{Size / 1_048_576.0:0.#} MB" : $"{Size / 1024.0:0} KB";
}

public sealed record InstallOutcome(string Title, bool Success, string Detail, bool RebootRequired);
