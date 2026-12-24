using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A HELLO accepted: the controller as it is now, its new link, and its
/// values by number if the server knows them already (Declared); else
/// DeclareNow, and the session takes no REPORT before its DECLARE.
/// </summary>
public sealed record HelloTaken(Thing Thing, ThingLink Link, IReadOnlyList<DeclaredValue> Declared, bool DeclareNow);
