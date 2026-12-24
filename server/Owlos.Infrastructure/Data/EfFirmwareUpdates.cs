using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The firmware sent over the air: a row per update, which firmware went to which controller (docs/PROTOCOL.md 12).</summary>
public sealed class EfFirmwareUpdates : IFirmwareUpdates
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfFirmwareUpdates(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(FirmwareUpdate update)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.FirmwareUpdates.Add(update);
        await db.SaveChangesAsync();
    }

    public async Task Save(FirmwareUpdate update)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.FirmwareUpdates.Update(update);
        await db.SaveChangesAsync();
    }

    public async Task<FirmwareUpdate?> LastOf(Guid thingId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareUpdates.AsNoTracking().Where(u => u.ThingId == thingId).OrderByDescending(u => u.Created).FirstOrDefaultAsync();
    }
}
