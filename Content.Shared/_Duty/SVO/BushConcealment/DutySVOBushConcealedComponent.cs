// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._Duty.SVO.BushConcealment;

/// <summary>
/// Состояние сущности, находящейся внутри одного или нескольких маскирующих кустов.
/// Создаётся и управляется сервером; сетевые поля используются клиентом для плавного
/// проявления силуэта вплотную и исключений для владельца, призраков и администраторов.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutySVOBushConcealedComponent : Component
{
    /// <summary>Активна ли в данный момент маскировка от куста.</summary>
    [DataField, AutoNetworkedField]
    public bool Concealed;

    /// <summary>Значение visibility при полной маскировке.</summary>
    [DataField, AutoNetworkedField]
    public float ConcealedVisibility = -1.0f;

    /// <summary>Дистанция проявления силуэта вплотную (тайлы).</summary>
    [DataField, AutoNetworkedField]
    public float ProximityRevealDistance = 1.15f;

    /// <summary>Дистанция полной маскировки (тайлы).</summary>
    [DataField, AutoNetworkedField]
    public float ProximityHideDistance = 2.15f;

    /// <summary>Значение visibility на дистанции осмотра вплотную.</summary>
    [DataField, AutoNetworkedField]
    public float ProximityRevealVisibility = 0.65f;

    // --- Серверное состояние (не сетевые поля) ---

    /// <summary>Кусты, с сенсорными фикстурами которых сейчас пересекается сущность.</summary>
    [ViewVariables]
    public HashSet<EntityUid> ActiveBushes = new();

    /// <summary>Добавлен ли StealthComponent именно этой системой.</summary>
    [ViewVariables]
    public bool ManagedStealth;

    /// <summary>Был ли на сущности свой StealthComponent до входа в куст.</summary>
    [ViewVariables]
    public bool HadPreExistingStealth;

    [ViewVariables]
    public bool PrevEnabled;

    [ViewVariables]
    public bool PrevEnabledOnDeath = true;

    [ViewVariables]
    public float PrevLastVisibility = 1f;

    [ViewVariables]
    public float PrevMinVisibility = -1f;

    [ViewVariables]
    public float PrevMaxVisibility = 1.5f;

    [ViewVariables]
    public float PrevExamineThreshold = 0.5f;

    [ViewVariables]
    public float PrevShimmerFrequency = 1f;

    [ViewVariables]
    public string PrevExaminedDesc = "stealth-visual-effect";

    /// <summary>Время окончания демаскировки после выстрела.</summary>
    [ViewVariables]
    public TimeSpan RevealUntil;

    /// <summary>Момент, с которого сущность неподвижно лежит без демаскирующих факторов.</summary>
    [ViewVariables]
    public TimeSpan? StationarySince;

    /// <summary>Позиция на прошлой проверке для отлова перетаскивания и телепортов.</summary>
    [ViewVariables]
    public Vector2 LastWorldPos;

    [ViewVariables]
    public EntityUid? LastMapUid;

    [ViewVariables]
    public TimeSpan LastCheckTime;

    /// <summary>Защита от повторного восстановления состояния при удалении компонента.</summary>
    [ViewVariables]
    public bool CleanedUp;
}
