using WuFallback.Core;

namespace WuFallback.Gui;

/// <summary>Zeile der Update-Liste (Auswahl per Checkbox).</summary>
public sealed class UpdateRow
{
    public UpdateRow(UpdateItem item)
    {
        Item = item;
        // Feature-Upgrades und Treiber sind nie vorausgewählt.
        IsSelected = !item.IsUpgrade && !item.IsDriver;
    }

    public UpdateItem Item { get; }
    public bool IsSelected { get; set; }
    public string Title => Item.Title;
    public string Kb => Item.IsUpgrade ? $"{Item.Kb} · Feature-Upgrade" : Item.Kb;
    public string SizeText => Item.SizeText;
}
