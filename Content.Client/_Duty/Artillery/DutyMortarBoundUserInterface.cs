// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.Artillery;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Duty.Artillery;

[UsedImplicitly]
public sealed class DutyMortarBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private DutyMortarWindow? _window;

    public DutyMortarBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DutyMortarWindow>();

        _window.OnSetTarget += (x, y) => SendMessage(new DutyMortarSetTargetMessage(x, y));
        _window.OnSetDial += (x, y) => SendMessage(new DutyMortarSetDialMessage(x, y));
        _window.OnFire += () => SendMessage(new DutyMortarFireMessage());
        _window.OnToggleLaserMode += enabled => SendMessage(new DutyMortarToggleLaserModeMessage(enabled));
        _window.OnPullDesignatorTarget += () => SendMessage(new DutyMortarPullDesignatorTargetMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is DutyMortarUiState mortarState)
            _window?.UpdateState(mortarState);
    }
}
