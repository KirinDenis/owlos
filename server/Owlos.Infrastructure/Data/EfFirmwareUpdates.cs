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
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // its row is gone: its account was deleted while it went
        }
    }

    public async Task<FirmwareUpdate?> LastOf(Guid thingId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareUpdates.AsNoTracking().Where(u => u.ThingId == thingId).OrderByDescending(u => u.Created).FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<Guid>> Going()
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareUpdates.AsNoTracking()
            .Where(u => u.State == UpdateState.Waiting || u.State == UpdateState.Sending)
            .Select(u => u.BuildId)
            .Distinct()
            .ToListAsync();
    }

    public async Task<IReadOnlyList<FirmwareUpdate>> OfOwner(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareUpdates.AsNoTracking().Where(u => u.OwnerId == ownerId).OrderByDescending(u => u.Created).ToListAsync();
    }

    public async Task RemoveAllOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.FirmwareUpdates.Where(u => u.OwnerId == ownerId).ExecuteDeleteAsync();
    }
}
