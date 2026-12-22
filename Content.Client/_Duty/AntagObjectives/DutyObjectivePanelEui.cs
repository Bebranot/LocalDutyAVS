// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Eui;
using Content.Shared._Duty.AntagObjectives;
using Content.Shared.Eui;
using JetBrains.Annotations;

namespace Content.Client._Duty.AntagObjectives;

/// <summary>
/// Клиентская половина панели заданий (<c>dutymissiond</c>). Имя совпадает с серверным
/// <c>Content.Server._Duty.AntagObjectives.DutyObjectivePanelEui</c> — EUI сопоставляются по имени типа.
/// </summary>
[UsedImplicitly]
public sealed class DutyObjectivePanelEui : BaseEui
{
    private readonly DutyObjectivePanelWindow _window;

    public DutyObjectivePanelEui()
    {
        _window = new DutyObjectivePanelWindow();
        _window.OnClose += () => SendMessage(new CloseEuiMessage());

        _window.OnSelectPlayer += user => SendMessage(new DutyObjectiveSelectPlayerMessage(user));
        _window.OnRefresh += () => SendMessage(new DutyObjectiveRefreshMessage());
        _window.OnAddPrototype += (id, notify) => SendMessage(new DutyObjectiveAddPrototypeMessage(id, notify));
        _window.OnAddCustom += (title, desc, notify) => SendMessage(new DutyObjectiveAddCustomMessage(title, desc, notify));
        _window.OnEditCustom += (obj, title, desc, notify) => SendMessage(new DutyObjectiveEditCustomMessage(obj, title, desc, notify));
        _window.OnRemove += (obj, notify) => SendMessage(new DutyObjectiveRemoveMessage(obj, notify));
        _window.OnSetForced += (obj, state) => SendMessage(new DutyObjectiveSetForcedMessage(obj, state));
        _window.OnSetTarget += (obj, mind, notify) => SendMessage(new DutyObjectiveSetTargetMessage(obj, mind, notify));
    }

    public override void Opened()
    {
        base.Opened();
        _window.OpenCentered();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is DutyObjectivePanelEuiState s)
            _window.UpdateState(s);
    }

    public override void Closed()
    {
        base.Closed();
        _window.Close();
    }
}
