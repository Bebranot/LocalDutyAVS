// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank;

/// <summary>
/// Голоса экипажа. Слышны только внутри интерьера: глобальный звук для тех, кто сидит в танке.
/// Аварийные реплики пробивают общий кулдаун, обычные — нет.
/// </summary>
public sealed partial class DutyTankCrewVoiceSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IGameTiming _timing = default!;

    private const string CrewPath = "/Audio/_Duty/T90M/Crew/crew_";

    private static readonly TimeSpan AnyCooldown = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan LineCooldown = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.25);

    /// <summary>Тронулись после такой стоянки — экипаж комментирует.</summary>
    private const float StandBeforeMove = 3f;

    /// <summary>Доля целостности корпуса, ниже которой «броня пробита» и «покинуть машину»; выше порога + запас флаги сбрасываются.</summary>
    private const float ArmorBreachedFraction = 0.5f;
    private const float BailOutFraction = 0.15f;
    private const float HullHysteresis = 0.1f;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankEngineStateChangedEvent>(OnEngineState);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);
        SubscribeLocalEvent<DutyTankCannonLoadedEvent>(OnCannonLoaded);
        SubscribeLocalEvent<DutyTankCannonLoadingEvent>(OnCannonLoading);
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);
    }

    private void OnCannonLoaded(ref DutyTankCannonLoadedEvent ev)
    {
        var voice = EnsureComp<DutyTankCrewVoiceComponent>(ev.Tank);
        if (Say(ev.Tank, voice.ReadyAlt ? "gunner_ready_2" : "gunner_ready", false))
            voice.ReadyAlt = !voice.ReadyAlt;
    }

    private void OnCannonLoading(ref DutyTankCannonLoadingEvent ev)
    {
        // Тип снаряда определяем по прототипу хардпоинта: на пушке отдельного поля «тип» нет.
        var id = MetaData(ev.Cannon).EntityPrototype?.ID;
        if (id == null)
            return;

        var line = id.Contains("APFSDS", StringComparison.Ordinal) ? "loading_ap_1"
            : id.Contains("HEFrag", StringComparison.Ordinal) ? "loading_he_1"
            : id.Contains("HEAT", StringComparison.Ordinal) ? "loading_heat_1"
            : null;

        if (line != null)
            Say(ev.Tank, line, false);
    }

    private void OnCannonFired(ref DutyTankCannonFiredEvent ev)
    {
        Say(ev.Tank, "gunner_shot", false);
    }

    private void OnEngineState(ref DutyTankEngineStateChangedEvent ev)
    {
        if (ev.New == DutyTankEngineState.Running && ev.Old == DutyTankEngineState.Cranking)
        {
            Say(ev.Tank, "engine_start", false);
            return;
        }

        if (ev.New != DutyTankEngineState.Off || ev.Old != DutyTankEngineState.Running)
            return;

        if (ev.Reason == DutyTankEngineChangeReason.Normal)
            Say(ev.Tank, "engine_stop", false);
        else
            Say(ev.Tank, "engine_stalled", true);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        if (ev.Module == DutyTankModule.Engine && ev.Old <= 0f && ev.New > 0f)
        {
            Say(ev.Tank, "engine_repaired", false);
            return;
        }

        var broke = ev.Old > 0f && ev.New <= 0f;
        var line = broke
            ? ev.Module switch
            {
                DutyTankModule.LeftTrack or DutyTankModule.RightTrack => "track_lost",
                DutyTankModule.Engine => "engine_stalled",
                DutyTankModule.Autoloader => "autoloader_damaged",
                DutyTankModule.TurretDrive => "stabilizer_damaged",
                DutyTankModule.Transmission => "driver_damaged",
                _ => null,
            }
            : null;

        // Конкретная поломка важнее общего «попали».
        if (line != null && Say(ev.Tank, line, true))
            return;

        if (ev.Old - ev.New >= 10f)
            Say(ev.Tank, "weve_been_hit", true);
    }

    private void OnFireChanged(ref DutyTankFireChangedEvent ev)
    {
        if (ev.OnFire)
            Say(ev.Tank, "fire", true);
        else
            Say(ev.Tank, "fire_extinguished", false);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        var query = EntityQueryEnumerator<DutyTankDriveComponent, GridVehicleMoverComponent, VehicleInteriorComponent>();
        while (query.MoveNext(out var uid, out _, out var mover, out var interior))
        {
            if (interior.Passengers.Count == 0)
                continue;

            // Компонент создаётся один раз; на каждом тике EnsureComp не нужен.
            if (!TryComp(uid, out DutyTankCrewVoiceComponent? voice))
                voice = EnsureComp<DutyTankCrewVoiceComponent>(uid);

            if (now < voice.NextPoll)
                continue;

            voice.NextPoll = now + PollInterval;
            var dt = (float) PollInterval.TotalSeconds;
            var speed = mover.CurrentSpeed;
            var abs = MathF.Abs(speed);

            if (abs > 1f)
                voice.WasMoving = true;

            // Раньше ждали «>1 → <0.1» в одном опросе, а танк тормозит дольше 0,25 с: реплика почти не звучала.
            if (abs < 0.1f)
            {
                if (voice.WasMoving)
                {
                    voice.WasMoving = false;
                    Say(uid, "move_stop", false);
                }

                voice.StandTime += dt;
            }
            else
            {
                if (abs > 0.3f && voice.StandTime >= StandBeforeMove)
                    Say(uid, speed > 0f ? "move_forward" : "move_backward", false);

                voice.StandTime = 0f;
            }

            voice.LastSpeed = abs;

            CheckHull(uid, voice);
        }
    }

    /// <summary>Реплики по целостности корпуса: пробитие брони и приказ покинуть машину.</summary>
    private void CheckHull(EntityUid tank, DutyTankCrewVoiceComponent voice)
    {
        if (!TryComp(tank, out HardpointIntegrityComponent? hull) || hull.MaxIntegrity <= 0f)
            return;

        var fraction = hull.Integrity / hull.MaxIntegrity;

        if (fraction < BailOutFraction)
        {
            if (!voice.BailOutSaid && Say(tank, "bail_out", true))
                voice.BailOutSaid = true;
        }
        else if (fraction > BailOutFraction + HullHysteresis)
        {
            voice.BailOutSaid = false;
        }

        if (fraction < ArmorBreachedFraction)
        {
            if (!voice.ArmorBreachedSaid && Say(tank, "armor_breached", true))
                voice.ArmorBreachedSaid = true;
        }
        else if (fraction > ArmorBreachedFraction + HullHysteresis)
        {
            voice.ArmorBreachedSaid = false;
        }
    }

    /// <summary>Реплика экипажа внутри танка. false — если заглушили кулдауны или слушать некому.</summary>
    private bool Say(EntityUid tank, string line, bool emergency)
    {
        if (!TryComp(tank, out VehicleInteriorComponent? interior) || interior.Passengers.Count == 0)
            return false;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var now = _timing.CurTime;

        if (!emergency && now < voice.NextAny)
            return false;

        if (voice.NextLine.TryGetValue(line, out var next) && now < next)
            return false;

        var filter = Filter.Empty();
        var any = false;
        foreach (var passenger in interior.Passengers)
        {
            if (TerminatingOrDeleted(passenger) || !TryComp(passenger, out ActorComponent? actor))
                continue;

            filter.AddPlayer(actor.PlayerSession);
            any = true;
        }

        if (!any)
            return false;

        voice.NextAny = now + AnyCooldown;
        voice.NextLine[line] = now + LineCooldown;
        _audio.PlayGlobal(new SoundPathSpecifier(CrewPath + line + ".ogg"), filter, false);
        return true;
    }
}
