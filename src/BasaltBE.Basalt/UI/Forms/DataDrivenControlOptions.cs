namespace BasaltBE.Basalt.UI.Forms;

public readonly record struct DataDrivenControlOptions(
    bool Hidden = false,
    bool Disabled = false,
    string? Tooltip = null,
    string? Description = null
);
