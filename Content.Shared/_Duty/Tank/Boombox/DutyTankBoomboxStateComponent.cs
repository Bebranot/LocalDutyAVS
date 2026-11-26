// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Audio.Jukebox;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Tank.Boombox;

/// <summary>
/// Что сейчас играет бумбокс внутри танка. Висит на самом танке (внешняя карта), пока музыка играет:
/// сам бумбокс лежит на карте интерьера и снаружи в PVS не попадает, а слышать его глухо через броню должны и снаружи.
/// Клиент по этому состоянию сам сводит звук: стерео для экипажа, смотрящего наружу, и глухое моно на корпусе для остальных.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyTankBoomboxStateComponent : Component
{
    [AutoNetworkedField]
    public ProtoId<JukeboxPrototype> Track;

    /// <summary>Момент CurTime, в который трек был бы на нулевой секунде: позиция = CurTime - StartTime.</summary>
    [AutoNetworkedField]
    public TimeSpan StartTime;

    /// <summary>Громкость бумбокса в дБ, как у его собственного потока.</summary>
    [AutoNetworkedField]
    public float Volume;

    /// <summary>
    /// Сам бумбокс в интерьере. Экипажу он виден (интерьер в PVS), и клиент подтягивает к общему времени
    /// и его поток: движок пересинхронизирует позицию только при приходе состояния, а между ними источник уплывает.
    /// </summary>
    [AutoNetworkedField]
    public EntityUid? Boombox;
}
