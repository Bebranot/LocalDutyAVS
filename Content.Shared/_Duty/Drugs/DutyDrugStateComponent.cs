// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Drugs;

/// <summary>
/// Фармакологический класс вещества. Ощущения задаются классом, а не конкретным реагентом:
/// морфин и опий в реальности ощущаются одинаково, а морфин и мет — совсем по-разному.
/// </summary>
[Serializable, NetSerializable]
public enum DutyDrugClass : byte
{
    Stimulant,
    Opioid,
    Cannabinoid,
    Psychedelic,
    Dissociative,
}

/// <summary>
/// Текущее «состояние под веществами», которое видит клиент владельца тела.
/// Сервер пересчитывает его раз в ~0.5 с и Dirty-ит только при заметном изменении,
/// а клиент сглаживает значения сам: в сеть уходит минимум, а на экране нет ступенек.
/// Вся логика нагрузки, толерантности и таймеров живёт в серверном компоненте нагрузки.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyDrugStateComponent : Component
{
    // Нужен только клиенту владельца тела (оверлей, вспышки боли) — остальным незачем знать, кто под чем.
    public override bool SendOnlyToOwner => true;

    /// <summary>Интенсивность стимулятора 0..1 (уже с учётом толерантности).</summary>
    [DataField, AutoNetworkedField]
    public float Stimulant;

    /// <summary>Интенсивность опиоида 0..1. Клиент глушит ей вспышки боли.</summary>
    [DataField, AutoNetworkedField]
    public float Opioid;

    [DataField, AutoNetworkedField]
    public float Cannabinoid;

    [DataField, AutoNetworkedField]
    public float Psychedelic;

    [DataField, AutoNetworkedField]
    public float Dissociative;

    /// <summary>Отходняк после стимулятора 0..1: только визуал и фразы, без дебаффов.</summary>
    [DataField, AutoNetworkedField]
    public float StimCrash;

    public float Get(DutyDrugClass cls) => cls switch
    {
        DutyDrugClass.Stimulant => Stimulant,
        DutyDrugClass.Opioid => Opioid,
        DutyDrugClass.Cannabinoid => Cannabinoid,
        DutyDrugClass.Psychedelic => Psychedelic,
        DutyDrugClass.Dissociative => Dissociative,
        _ => 0f,
    };

    public void Set(DutyDrugClass cls, float value)
    {
        switch (cls)
        {
            case DutyDrugClass.Stimulant: Stimulant = value; break;
            case DutyDrugClass.Opioid: Opioid = value; break;
            case DutyDrugClass.Cannabinoid: Cannabinoid = value; break;
            case DutyDrugClass.Psychedelic: Psychedelic = value; break;
            case DutyDrugClass.Dissociative: Dissociative = value; break;
        }
    }
}
