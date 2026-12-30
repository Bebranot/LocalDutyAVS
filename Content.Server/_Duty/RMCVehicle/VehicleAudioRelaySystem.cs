using System;
using System.Collections.Generic;
using Content.Server._Duty.Tank.Crew; // _Duty
using Content.Shared._Duty.Tank.Boombox; // _Duty
using Content.Shared._Duty.Tank.Crew; // _Duty
using Content.Shared._Duty.Tank.Hatch; // _Duty
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Audio.Jukebox; // _Duty
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._RMC14.Vehicle;

public sealed class VehicleAudioRelaySystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedDutyTankCrewSystem _tankCrew = default!; // _Duty
    [Dependency] private readonly DutyTankCrewMembershipSystem _tankMembership = default!; // _Duty

    private const float MuffleVolumeDb = -8f;
    private const float MaxFalloffDb = -20f;

    // _Duty-start: открытый люк танка пропускает звук в обе стороны
    /// <summary>Через открытый люк снаружи внутрь — почти без глушения.</summary>
    private const float OpenHatchMuffleVolumeDb = -3f;

    /// <summary>Звуки салона наружу через открытый люк: тише оригинала, слышно у самого танка.</summary>
    private const float OutwardVolumeDb = -4f;
    private const float OutwardMaxDistance = 10f;

    /// <summary>Длинное (музыка, гул) наружу не тащим — у бумбокса своя копия, остальное одноразовое.</summary>
    private const double OutwardMaxLengthSeconds = 8;

    /// <summary>Голосовые/эмоут-звуки экипажа не выводим наружу и не пускаем в закрытый люк.</summary>
    private static readonly string[] VoiceAudioPrefixes =
    {
        "/Audio/_Duty/T90M/Crew/",
        "/Audio/Voice/",
        "/Audio/ADT/Voice/",
        "/Audio/_ADT/Voice/",
        "/Audio/_Duty/Voice/",
    };

    /// <summary>
    /// Звуки автомата заряжания, для которых DutyTankCombatAudioSystem уже играет отдельные
    /// приглушаемые внутрикабинные версии: не ретранслируем внешнюю копию обратно экипажу,
    /// чтобы исключить двойное воспроизведение.
    /// </summary>
    private static readonly string[] CrewInteriorReplacedPrefixes =
    {
        "/Audio/_Duty/T90M/Turret/autoloader_",
    };

    private bool _relayingOut;

    // Длина файла не меняется — считаем один раз на путь, а не на каждый MoveEvent.
    private readonly Dictionary<string, TimeSpan> _lengthCache = new();

    // Звук ретранслируем один раз за жизнь аудио-сущности, а не на каждое её перемещение.
    private readonly HashSet<EntityUid> _relayed = new();
    // _Duty-end

    public override void Initialize()
    {
        SubscribeLocalEvent<AudioComponent, MoveEvent>(OnAudioMove);
        SubscribeLocalEvent<AudioComponent, ComponentShutdown>(OnAudioShutdown);
    }

    private void OnAudioShutdown(Entity<AudioComponent> ent, ref ComponentShutdown args)
    {
        _relayed.Remove(ent.Owner);
    }

    private TimeSpan GetCachedLength(string fileName, ResolvedPathSpecifier specifier)
    {
        if (!_lengthCache.TryGetValue(fileName, out var length))
        {
            length = _audio.GetAudioLength(specifier);
            _lengthCache[fileName] = length;
        }

        return length;
    }

    private void OnAudioMove(Entity<AudioComponent> ent, ref MoveEvent args)
    {
        var comp = ent.Comp;
        if (comp.Global || comp.Params.Loop || comp.FileName.Length == 0)
            return;

        // _Duty: собственная копия, выпущенная наружу, не должна снова уйти в салон
        if (_relayingOut)
            return;

        var soundMap = _transform.GetMapId(args.NewPosition);
        if (soundMap == MapId.Nullspace)
            return;

        if (!_relayed.Add(ent.Owner))
            return;

        // _Duty: потоки бумбокса/джукбокса не дублируем ни наружу, ни внутрь салона.
        if (IsBoomboxAudio(ent.Owner))
            return;

        // _Duty: звук на карте интерьера — выпустить наружу, если люк открыт
        if (TryRelayOutward(ent, args.NewPosition))
            return;

        var maxDistance = comp.Params.MaxDistance;
        if (maxDistance <= 0f)
            maxDistance = AudioParams.Default.MaxDistance;

        var links = EntityQueryEnumerator<VehicleInteriorLinkComponent>();
        while (links.MoveNext(out _, out var link))
        {
            var vehicle = link.Vehicle;
            if (Deleted(vehicle) || !TryComp(vehicle, out VehicleInteriorComponent? interior))
                continue;

            var isTank = _tankCrew.IsTankScoped(vehicle);
            var tankCrew = isTank ? _tankMembership.GetCrewMembers(vehicle) : null;
            if (isTank)
            {
                if (tankCrew!.Count == 0)
                    continue;
            }
            else if (interior.Passengers.Count == 0 && interior.Xenos.Count == 0)
            {
                continue;
            }

            if (!TryComp(vehicle, out TransformComponent? vehicleXform) || vehicleXform.MapID != soundMap)
                continue;

            var hatchOpen = TryComp(vehicle, out DutyTankHatchComponent? hatch) && hatch.Open;
            var isVoiceAudio = isTank && IsCabinOnlySound(comp.FileName);

            // _Duty: не дублируем звуки АЗ внутрь салона — DutyTankCombatAudioSystem отдаёт их напрямую с ducking.
            if (isTank && IsCrewInteriorReplacedSound(comp.FileName))
                continue;

            // _Duty: через закрытый люк Т-90М наружные голосовые/эмоут-звуки в салон не пропускаем.
            if (isVoiceAudio && !hatchOpen)
                continue;

            var effectiveMaxDistance = isVoiceAudio
                ? Math.Min(maxDistance, SharedDutyTankCrewSystem.OpenHatchOutsideSpeechRange)
                : maxDistance;

            if (!args.NewPosition.TryDistance(EntityManager, _transform, vehicleXform.Coordinates, out var distance) ||
                distance > effectiveMaxDistance)
            {
                continue;
            }

            // _Duty: открытый люк почти не глушит звук снаружи
            var muffle = hatchOpen ? OpenHatchMuffleVolumeDb : MuffleVolumeDb;
            if (isTank)
            {
                RelayToCrew(tankCrew!, comp, distance, effectiveMaxDistance, muffle);
            }
            else
            {
                RelayToOccupants(interior, comp, distance, effectiveMaxDistance, muffle);
            }
        }
    }

    private void RelayToCrew(HashSet<EntityUid> crew, AudioComponent source, float distance, float maxDistance, float muffle)
    {
        var specifier = new ResolvedPathSpecifier(source.FileName);
        var falloff = Math.Clamp(distance / maxDistance, 0f, 1f) * MaxFalloffDb;
        var sourceParams = source.Params;
        var audioParams = sourceParams.WithVolume(sourceParams.Volume + falloff + muffle);

        foreach (var occupant in crew)
        {
            RelayToOccupant(occupant, specifier, audioParams);
        }
    }

    private void RelayToOccupants(VehicleInteriorComponent interior, AudioComponent source, float distance, float maxDistance, float muffle) // _Duty: muffle
    {
        var specifier = new ResolvedPathSpecifier(source.FileName);
        var falloff = Math.Clamp(distance / maxDistance, 0f, 1f) * MaxFalloffDb;
        var sourceParams = source.Params;
        var audioParams = sourceParams.WithVolume(sourceParams.Volume + falloff + muffle); // _Duty: muffle

        foreach (var occupant in interior.Passengers)
        {
            RelayToOccupant(occupant, specifier, audioParams);
        }

        foreach (var occupant in interior.Xenos)
        {
            RelayToOccupant(occupant, specifier, audioParams);
        }
    }

    private void RelayToOccupant(EntityUid occupant, ResolvedSoundSpecifier specifier, AudioParams audioParams)
    {
        if (TerminatingOrDeleted(occupant) ||
            !TryComp(occupant, out ActorComponent? actor) ||
            IsListeningOutside(occupant))
        {
            return;
        }

        _audio.PlayGlobal(specifier, actor.PlayerSession, audioParams);
    }

    // _Duty-start: звук салона наружу через открытый люк
    private bool TryRelayOutward(Entity<AudioComponent> ent, EntityCoordinates position)
    {
        var mapUid = _transform.GetMap(position);
        if (!TryComp(mapUid, out VehicleInteriorLinkComponent? link))
            return false;

        var vehicle = link.Vehicle;
        if (!TryComp(vehicle, out DutyTankHatchComponent? hatch) || !hatch.Open || TerminatingOrDeleted(vehicle))
            return true;

        // Голос, речь экипажа и эмоуты кабины всегда остаются внутри, даже при открытом люке.
        if (_tankCrew.IsTankScoped(vehicle) && IsCabinOnlySound(ent.Comp.FileName))
            return true;

        // Поток джукбокса: снаружи его играет клиентская копия бумбокса.
        if (IsBoomboxAudio(ent.Owner))
            return true;

        var specifier = new ResolvedPathSpecifier(ent.Comp.FileName);
        if (GetCachedLength(ent.Comp.FileName, specifier).TotalSeconds > OutwardMaxLengthSeconds)
            return true;

        var sourceParams = ent.Comp.Params;
        var maxDistance = sourceParams.MaxDistance > 0f ? Math.Min(OutwardMaxDistance, sourceParams.MaxDistance) : OutwardMaxDistance;
        var audioParams = sourceParams
            .WithVolume(sourceParams.Volume + OutwardVolumeDb)
            .WithMaxDistance(maxDistance);

        _relayingOut = true;
        try
        {
            _audio.PlayPvs(specifier, vehicle, audioParams);
        }
        finally
        {
            _relayingOut = false;
        }

        return true;
    }

    private bool IsBoomboxAudio(EntityUid audioEntity)
    {
        var parent = Transform(audioEntity).ParentUid;
        return HasComp<JukeboxComponent>(parent) || HasComp<DutyTankBoomboxComponent>(parent);
    }

    private static bool IsCabinOnlySound(string fileName)
    {
        foreach (var prefix in VoiceAudioPrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsCrewInteriorReplacedSound(string fileName)
    {
        foreach (var prefix in CrewInteriorReplacedPrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
    // _Duty-end

    private bool IsListeningOutside(EntityUid occupant)
    {
        return TryComp(occupant, out VehicleViewToggleComponent? toggle) && toggle.IsOutside;
    }
}
