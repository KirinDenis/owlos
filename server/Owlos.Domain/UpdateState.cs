namespace Owlos.Domain;

/// <summary>Where a firmware sent over the air is (FirmwareUpdate).</summary>
public enum UpdateState
{
    /// <summary>Waiting for its controller's session: it goes once the controller has one.</summary>
    Waiting,

    /// <summary>Going to the controller now, into the app slot it does not run from.</summary>
    Sending,

    /// <summary>The controller has it whole and its signature held: it restarts into it, on trial (docs/PROTOCOL.md 12).</summary>
    Written,

    /// <summary>The controller came back with it and reached the server: it stays.</summary>
    Running,

    /// <summary>The controller came back with the firmware it had: the new one did not reach the server in time.</summary>
    WentBack,

    /// <summary>The controller would not take it (Words say why): sending it again changes nothing.</summary>
    Refused,

    /// <summary>It did not get through, or could not go (Words say why).</summary>
    Failed,
}
