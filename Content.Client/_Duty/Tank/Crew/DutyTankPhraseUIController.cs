// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using Content.Shared.ADT.CCVar;
using Content.Shared.Mobs.Systems;
using JetBrains.Annotations;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client._Duty.Tank.Crew;

/// <summary>
/// _Duty: Управляет радиальным меню быстрых голосовых фраз экипажа Т-90М.
/// Вызывается из EmotesUIController (клавиша OpenEmotesMenu / по умолчанию Y),
/// когда локальный игрок находится внутри Т-90М или на одном из его мест.
/// </summary>
[UsedImplicitly]
public sealed class DutyTankPhraseUIController : UIController
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEntityNetworkManager _net = default!;

    [UISystemDependency] private readonly SharedDutyTankCrewSystem _crew = default!;
    [UISystemDependency] private readonly MobStateSystem _mobState = default!;

    private DutyTankPhraseMenu? _menu;
    private EntityUid? _openTank;
    private DutyTankCrewRole _openRole;
    private TimeSpan _cooldownEnd = TimeSpan.Zero;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<DutyTankPhraseCooldownEvent>(OnCooldownReceived);
    }

    /// <summary>
    /// Возвращает true, если локальный игрок сейчас относится к Т-90М и меню было обработано.
    /// </summary>
    public bool TryToggleMenu(bool centered)
    {
        if (!TryGetEligibleCrewState(out var tank, out var role))
        {
            CloseMenu();
            return false;
        }

        if (_menu is { Visible: true })
        {
            CloseMenu();
            return true;
        }

        OpenMenu(tank, role, centered);
        return true;
    }

    public void CloseMenu()
    {
        if (_menu == null)
            return;

        var menu = _menu;
        _menu = null;
        _openTank = null;

        menu.OnPhraseSelected -= HandlePhraseSelected;
        menu.OnTickCheck = null;
        menu.OnPopupHide -= OnPopupHidden;
        menu.Close();
        menu.Dispose();
    }

    private void OnCooldownReceived(DutyTankPhraseCooldownEvent ev, EntitySessionEventArgs args)
    {
        _cooldownEnd = ev.CooldownEnd;
        _menu?.SetCooldownEnd(_cooldownEnd);
    }

    private void OpenMenu(EntityUid tank, DutyTankCrewRole role, bool centered)
    {
        CloseMenu();

        var menu = new DutyTankPhraseMenu();
        menu.SetContent(role, BuildCategories(role));
        menu.SetCooldownEnd(_cooldownEnd);
        menu.OnPhraseSelected += HandlePhraseSelected;
        menu.OnTickCheck = OnMenuTick;
        menu.OnPopupHide += OnPopupHidden;

        _menu = menu;
        _openTank = tank;
        _openRole = role;

        if (centered || _cfg.GetCVar(ADTCCVars.CenterRadialMenu))
            menu.OpenCenteredInViewport();
        else
            menu.OpenAtMousePosition(_input.MouseScreenPosition.Position);
    }

    private void OnPopupHidden()
    {
        if (_menu == null)
            return;

        var menu = _menu;
        _menu = null;
        _openTank = null;

        menu.OnPhraseSelected -= HandlePhraseSelected;
        menu.OnTickCheck = null;
        menu.OnPopupHide -= OnPopupHidden;
        menu.Dispose();
    }

    private void OnMenuTick()
    {
        if (_menu == null)
            return;

        if (!TryGetEligibleCrewState(out var tank, out var role) || tank != _openTank)
        {
            // Close() нельзя вызывать прямо посреди FrameUpdate дерева контролов.
            var menu = _menu;
            UIManager.DeferAction(() =>
            {
                if (_menu == menu)
                    CloseMenu();
            });
            return;
        }

        if (role != _openRole)
        {
            _openRole = role;
            _menu.SetContent(role, BuildCategories(role));
        }
    }

    private bool TryGetEligibleCrewState(out EntityUid tank, out DutyTankCrewRole role)
    {
        tank = default;
        role = DutyTankCrewRole.Passenger;

        if (_player.LocalEntity is not { Valid: true } local)
            return false;

        if (!_mobState.IsAlive(local))
            return false;

        if (!_crew.TryGetCrewTank(local, out tank))
            return false;

        if (EntityManager.Deleted(tank) || EntityManager.IsQueuedForDeletion(tank))
            return false;

        role = _crew.GetCrewRole(local, tank);
        return true;
    }

    private List<DutyTankPhraseMenu.CategoryItem> BuildCategories(DutyTankCrewRole role)
    {
        var phrasesByCat = new Dictionary<string, List<DutyTankPhrasePrototype>>();
        foreach (var phrase in _prototypes.EnumeratePrototypes<DutyTankPhrasePrototype>())
        {
            if (!phrase.IsAllowedFor(role))
                continue;

            if (!phrasesByCat.TryGetValue(phrase.Category, out var list))
            {
                list = new List<DutyTankPhrasePrototype>();
                phrasesByCat[phrase.Category] = list;
            }

            list.Add(phrase);
        }

        var categories = new List<DutyTankPhraseCategoryPrototype>();
        foreach (var cat in _prototypes.EnumeratePrototypes<DutyTankPhraseCategoryPrototype>())
        {
            if (!cat.IsAllowedFor(role))
                continue;

            if (!phrasesByCat.TryGetValue(cat.ID, out var list) || list.Count == 0)
                continue;

            categories.Add(cat);
        }

        categories.Sort((a, b) =>
        {
            var cmp = a.Order.CompareTo(b.Order);
            return cmp != 0 ? cmp : string.Compare(a.ID, b.ID, StringComparison.Ordinal);
        });

        var result = new List<DutyTankPhraseMenu.CategoryItem>(categories.Count);
        foreach (var cat in categories)
        {
            var rawPhrases = phrasesByCat[cat.ID];
            rawPhrases.Sort((a, b) =>
            {
                var cmp = a.Order.CompareTo(b.Order);
                return cmp != 0 ? cmp : string.Compare(a.ID, b.ID, StringComparison.Ordinal);
            });

            var items = new List<DutyTankPhraseMenu.PhraseItem>(rawPhrases.Count);
            foreach (var p in rawPhrases)
            {
                items.Add(new DutyTankPhraseMenu.PhraseItem(
                    p.ID,
                    Loc.GetString(p.LabelKey),
                    p.Icon,
                    p.IsShout,
                    p.Priority));
            }

            result.Add(new DutyTankPhraseMenu.CategoryItem(
                cat.ID,
                Loc.GetString(cat.LabelKey),
                cat.Icon,
                items));
        }

        return result;
    }

    private void HandlePhraseSelected(string phraseId)
    {
        _net.SendSystemNetworkMessage(new DutyTankPhraseRequestEvent
        {
            PhraseId = phraseId,
        });
    }
}
