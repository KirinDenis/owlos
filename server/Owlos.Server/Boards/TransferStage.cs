namespace Owlos.Server.Boards;

/// <summary>Where a session's transfer is: none, START waiting for its ACK, its chunks going, DONE waiting for its ACK.</summary>
public enum TransferStage { None, Starting, Sending, Finishing }
