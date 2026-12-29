using System;
using Content.Shared._RMC14.UserInterface;
using Content.Shared._RMC14.Vehicle;
using Robust.Client.UserInterface;

namespace Content.Client._RMC14.Vehicle.Ui;

public sealed class VehicleWeaponsBoundUserInterface : BoundUserInterface, IRefreshableBui
{
    private VehicleWeaponsMenu? _menu;

    public VehicleWeaponsBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _menu = new VehicleWeaponsMenu();
        _menu.OnClose += Close;

        // _Duty: KeepSelected = true защищает от случайного снятия оружия повторным кликом в бою.
        _menu.OnSelect += (mountedEntity, keepSelected) =>
            SendMessage(new VehicleWeaponsSelectMessage(mountedEntity, keepSelected));
        _menu.OnToggleStabilization += enabled =>
            SendMessage(new VehicleWeaponsStabilizationMessage(enabled));
        _menu.OnToggleAutoTurret += enabled =>
            SendMessage(new VehicleWeaponsAutoModeMessage(enabled));

        _menu.Open();
        Refresh();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
            return;

        if (_menu != null)
            _menu.OnClose -= Close;

        _menu?.Close();
        _menu = null;
    }

    public void Refresh()
    {
        if (_menu is not { IsOpen: true })
            return;

        if (!EntMan.EntityExists(Owner) || !EntMan.TryGetComponent(Owner, out VehicleWeaponsSeatComponent? seat))
        {
            Close();
            return;
        }

        var weaponsState = seat.Ui;
        if (weaponsState.Vehicle.Valid &&
            EntMan.TryGetEntity(weaponsState.Vehicle, out var vehicleUid) &&
            vehicleUid != null &&
            !EntMan.EntityExists(vehicleUid.Value))
        {
            Close();
            return;
        }

        _menu.UpdateState(weaponsState);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);

        if (message is VehicleWeaponsCooldownFeedbackMessage cooldown)
            _menu?.FlashCooldownFeedback(cooldown.RemainingSeconds);
    }
}
