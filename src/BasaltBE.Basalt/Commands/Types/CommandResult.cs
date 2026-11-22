namespace BasaltBE.Basalt.Commands.Types;

public readonly record struct CommandResult(bool Success, string Message) {
    public bool SuppressOutput { get; init; }
}
