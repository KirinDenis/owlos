using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// PUT /api/things/{id}/wiring {chip, devices}: the whole wiring of my
/// controller. It is checked against the chip (WiringCheck) and kept only
/// when nothing is wrong; then it goes to the controller at once if it is
/// online (LiveKind.Wiring), else when it next says HELLO. The screens of
/// displays no longer wired are forgotten.
/// </summary>
public sealed class SetWiring
{
    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;

    public SetWiring(Accounts accounts, Catalog catalog, IScreens screens)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
    }

    public async Task<Result<WiringOutcome>> Handle(Authed me, Guid id, WiringRequest r, Caller caller)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        string chip = t.Chip;
        string asked = (r.Chip ?? "").Trim();
        if (asked.Length > 0 && asked != t.Chip)
        {
            if (WiringViews.ChipSaid(t))
            {
                return Refused("", "chip", $"The controller says it is an {t.Chip}: the wiring is for that chip.");
            }

            chip = asked;
        }

        if (chip.Length == 0)
        {
            return Refused("", "chip", "Choose the controller's chip first: its pins depend on it.");
        }

        WiringResult checkedWiring = WiringCheck.Check(_catalog, chip, r.Devices);
        if (!checkedWiring.Ok)
        {
            return Result<WiringOutcome>.Success(new WiringOutcome(null, checkedWiring.Problems));
        }

        t.ChooseChip(chip);
        t.Rewire(checkedWiring.Devices, WiringBytes.Crc(checkedWiring.Devices));
        await _accounts.Things.Update(t);
        List<string> displays = checkedWiring.Devices.Where(d => _catalog.Driver(d.Driver)?.Kind == CatalogDriver.Display).Select(d => d.Id).ToList();
        await _screens.RemoveAllBut(t.Id, displays);
        await _accounts.Log(me.User.Id, ThingActivity.Wired, caller, t.Id.ToString());
        _accounts.Live.Publish(new LiveEvent(LiveKind.Wiring, t.OwnerId, t.Id, "", "", t.WiringCrc.ToString(System.Globalization.CultureInfo.InvariantCulture), _accounts.Now));
        return Result<WiringOutcome>.Success(new WiringOutcome(WiringViews.Of(t, _catalog), Array.Empty<WiringProblem>()));
    }

    private static Result<WiringOutcome> Refused(string device, string field, string message) =>
        Result<WiringOutcome>.Success(new WiringOutcome(null, new[] { new WiringProblem(device, field, message) }));
}
