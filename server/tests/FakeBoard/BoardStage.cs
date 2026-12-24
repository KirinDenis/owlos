namespace Owlos.FakeBoard;

/// <summary>Where a board is: saying HELLO, in a session, or stopped by an answer it cannot get past (a wrong key, removed).</summary>
public enum BoardStage { Hello, Session, Stopped }
