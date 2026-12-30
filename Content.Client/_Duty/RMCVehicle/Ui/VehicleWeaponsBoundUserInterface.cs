using System;
using Content.Shared._RMC14.UserInterface;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Robust.Client.Player;
using Robust.Client.UserInterface;

namespace Content.Client._RMC14.Vehicle.Ui;

public sealed class VehicleWeaponsBoundUserInterface : BoundUserInterface, IRefreshableBui
{
    private readonly IPlayerManager _player = IoCManager.Resolve<IPlayerManager>();
    private VehicleWeaponsMenu? _menu;

    public VehicleWeaponsBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        if (!IsLocalSeatAuthorized(out _))
        {
            Close();
            return;
        }

        _menu = new VehicleWeaponsMenu();
        _menu.OnClose += Close;

        // _Duty: KeepSelected = true защищает от случайного снятия оружия повторным кликом в бою.
        _menu.OnSelect += (mountedEntity, keepSelected) =>
            SendMessage(new VehicleWeaponsSelectMessage(mountedEntity, keepSelected));
        _menu.OnOrder += mountedEntity =>
            SendMessage(new VehicleWeaponsOrderMessage(mountedEntity));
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

        if (!IsLocalSeatAuthorized(out var seat))
        {
            Close();
            return;
        }

        var weaponsState = seat.Ui;
        if (weaponsState.Vehicle.Valid && !weaponsState.AllowUiSelection)
        {
            Close();
            return;
        }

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

    private bool IsLocalSeatAuthorized(out VehicleWeaponsSeatComponent seat)
    {
        seat = default!;

        if (!EntMan.EntityExists(Owner) ||
            !EntMan.TryGetComponent(Owner, out VehicleWeaponsSeatComponent? seatComp))
        {
            return false;
        }

        if (!seatComp.AllowUiSelection || EntMan.HasComponent<VehicleDriverSeatComponent>(Owner))
            return false;

        if (_player.LocalEntity is not { } local ||
            !EntMan.TryGetComponent(local, out BuckleComponent? buckle) ||
            buckle.BuckledTo != Owner)
        {
            return false;
        }

        seat = seatComp;
        return true;
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);

        if (message is VehicleWeaponsCooldownFeedbackMessage cooldown)
            _menu?.FlashCooldownFeedback(cooldown.RemainingSeconds);
        else if (message is VehicleWeaponsOrderFeedbackMessage orderFeedback)
            _menu?.ShowOrderFeedback(orderFeedback.Kind, orderFeedback.Message, orderFeedback.MountedEntity);
    }
}
