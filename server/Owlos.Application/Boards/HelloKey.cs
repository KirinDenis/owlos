using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A controller a HELLO names, and its secret, out of its sealed box: what opens the HELLO.</summary>
public sealed record HelloKey(Thing Thing, byte[] Secret);
