namespace Owlos.Domain;

/// <summary>Where a firmware build is (FirmwareBuild).</summary>
public enum BuildState
{
    /// <summary>Waiting for the server's builder, which builds one firmware at a time.</summary>
    Queued,

    /// <summary>ESP-IDF builds it now.</summary>
    Running,

    /// <summary>Built: its parts and its manifest wait to be written to the controller.</summary>
    Done,

    /// <summary>It did not come right: its log says why.</summary>
    Failed,
}
