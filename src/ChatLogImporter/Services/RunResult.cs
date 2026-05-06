namespace ChatLogImporter.Services;

public sealed class RunResult
{
    public List<RunMessage> Messages { get; } = [];

    public bool HadErrors { get; set; }
}

public readonly record struct RunMessage(RunMessageLevel Level, string Text);

public enum RunMessageLevel
{
    Information,
    Warning,
    Error
}
