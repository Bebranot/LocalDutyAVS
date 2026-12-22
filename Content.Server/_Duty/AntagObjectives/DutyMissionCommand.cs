// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration;
using Content.Server.EUI;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Network;

namespace Content.Server._Duty.AntagObjectives;

/// <summary>
/// <c>dutymissiond [ckey]</c> — открывает панель заданий антагонистов; с ckey сразу выбирает игрока.
/// Права — узел roles_antag (как у addobjective), см. permissions.yml.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class DutyMissionCommand : LocalizedCommands
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private EuiManager _eui = default!;

    public override string Command => "dutymissiond";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } admin)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length > 1)
        {
            shell.WriteError(Loc.GetString("cmd-dutymissiond-invalid-args"));
            return;
        }

        NetUserId? selected = null;
        if (args.Length == 1)
        {
            // По данным игрока, а не по сессии: цели отключившегося антага тоже правятся.
            if (!_players.TryGetPlayerDataByUsername(args[0], out var data))
            {
                shell.WriteError(Loc.GetString("cmd-dutymissiond-player-not-found", ("ckey", args[0])));
                return;
            }

            selected = data.UserId;
        }

        _eui.OpenEui(new DutyObjectivePanelEui(selected), admin);
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length != 1)
            return CompletionResult.Empty;

        return CompletionResult.FromHintOptions(CompletionHelper.SessionNames(),
            Loc.GetString("cmd-dutymissiond-hint"));
    }
}
