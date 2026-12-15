namespace uCodeFirst.Configuration;

internal sealed class CodeFirstOptions
{
    // When true, startup syncs the C# schema into the database. Turn this on in development only (e.g. in
    // appsettings.Development.json) — other environments get the schema through uSync, as usual.
    public bool Enabled { get; set; } = true;

    // Only consulted when Enabled is false. True computes the same plan sync would apply and logs it — a
    // warning when the database differs from the code, which doubles as a "schema drift / forgot the uSync
    // import" alarm. False skips all startup work (the backoffice dashboard can still compute a plan on
    // demand).
    public bool DryRunOnStartup { get; set; } = true;

    public CodeFirstStrategy Strategy { get; set; } = CodeFirstStrategy.NonDestructive;

    // Logs a per-operation timing breakdown (every database call, diff and pass, plus the slowest individual
    // operations) after the startup sync or dry run. For profiling startup — off by default.
    public bool DetailedTimings { get; set; }
}

internal enum CodeFirstStrategy
{
    NonDestructive,
    Destructive
}
