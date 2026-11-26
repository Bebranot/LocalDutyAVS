// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Engine;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Duty.Tank.DriverPanel;

/// <summary>Клиентская часть щитка мехвода: открывает окно приборов и пересылает нажатия серверу.</summary>
[UsedImplicitly]
public sealed class DutyTankDriverBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private DutyTankDriverWindow? _window;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DutyTankDriverWindow>();
        _window.OnSwitch += (which, on) => SendMessage(new DutyTankSwitchMessage(which, on));
        _window.OnButton += button => SendMessage(new DutyTankButtonMessage(button));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is DutyTankDriverUiState s)
            _window?.UpdateState(s);
    }
}
