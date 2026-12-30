// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.Artillery;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Duty.Artillery;

[UsedImplicitly]
public sealed class DutyRangefinderBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private DutyRangefinderWindow? _window;

    public DutyRangefinderBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DutyRangefinderWindow>();

        _window.OnSetMode += mode => SendMessage(new DutyRangefinderSetModeMessage(mode));
        _window.OnRelayToMortar += () => SendMessage(new DutyRangefinderRelayToMortarMessage());
        _window.OnClear += () => SendMessage(new DutyRangefinderClearMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is DutyRangefinderUiState rangefinderState)
            _window?.UpdateState(rangefinderState);
    }
}
