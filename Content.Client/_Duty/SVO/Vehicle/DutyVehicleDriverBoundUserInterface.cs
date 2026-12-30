// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.SVO.Vehicle;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Duty.SVO.Vehicle;

/// <summary>Клиентская часть приборной панели водителя транспорта СВО.</summary>
[UsedImplicitly]
public sealed class DutyVehicleDriverBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private DutyVehicleDriverWindow? _window;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DutyVehicleDriverWindow>();
        _window.OnButton += button => SendMessage(new DutyVehicleButtonMessage(button));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is DutyVehicleDriverUiState s)
            _window?.UpdateState(s);
    }
}
