// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.SVO.BushConcealment;

/// <summary>
/// Помечает плотный куст мягкой маскировки: лежащий неподвижно внутри сенсорной фикстуры боец
/// скрывается от удалённых наблюдателей через StealthComponent, но остаётся видимым вплотную,
/// для призраков и администраторов. Пули и урон не блокируются.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutySVOBushConcealmentComponent : Component
{
    /// <summary>Идентификатор мягкой сенсорной фикстуры куста.</summary>
    [DataField]
    public string FixtureId = "concealment";

    /// <summary>Порог скорости (тайлов/с), выше которого лежащий боец считается движущимся.</summary>
    [DataField, AutoNetworkedField]
    public float MoveSpeedThreshold = 0.25f;

    /// <summary>Время демаскировки (сек) после выстрела из куста.</summary>
    [DataField, AutoNetworkedField]
    public float ShotRevealDuration = 3.5f;

    /// <summary>Задержка перед повторной маскировкой (сек) после остановки лёжа.</summary>
    [DataField, AutoNetworkedField]
    public float ConcealDelay = 0.35f;

    /// <summary>Целевое значение visibility в StealthComponent при полной маскировке ([-1..1]).</summary>
    [DataField, AutoNetworkedField]
    public float ConcealedVisibility = -1.0f;

    /// <summary>Дистанция (тайлы), на которой силуэт становится заметным при осмотре вплотную.</summary>
    [DataField, AutoNetworkedField]
    public float ProximityRevealDistance = 1.15f;

    /// <summary>Дистанция (тайлы), начиная с которой действует полная маскировка.</summary>
    [DataField, AutoNetworkedField]
    public float ProximityHideDistance = 2.15f;

    /// <summary>Прозрачность кроны куста на клиенте, когда внутри него находится локальный игрок.</summary>
    [DataField, AutoNetworkedField]
    public float CanopyFadeAlpha = 0.45f;
}
