// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Duty.Tank.Boombox;

/// <summary>
/// Чистые правила синхронизации копии бумбокса: без жёстких перематываний при мелком джиттере,
/// с перезапуском только при реальном серверном сдвиге старта или подтверждённом сильном рассинхроне.
/// </summary>
public static class DutyTankBoomboxSync
{
    /// <summary>Порог сдвига серверного <see cref="DutyTankBoomboxStateComponent.StartTime"/> (перемотка, петля, пауза/возобновление).</summary>
    public const double ServerSeekRestartSeconds = 0.25;

    /// <summary>Порог сильного рассинхрона (долгий фриз, пауза ОС, сворачивание окна).</summary>
    public const double SevereDriftSeconds = 1.5;

    /// <summary>Сколько проверок подряд должно подтвердить сильный рассинхрон перед восстановлением.</summary>
    public const int RequiredDriftStrikes = 2;

    /// <summary>Минимальный запас до конца трека при старте или восстановлении копии.</summary>
    public const double EndMarginSeconds = 0.1;

    /// <summary>Запас до конца трека при проверке рассинхрона (избегаем скачка перед завершением).</summary>
    public const double DriftEndMarginSeconds = 0.5;

    public static bool ShouldRestartForStartShift(TimeSpan previousStart, TimeSpan nextStart)
    {
        return Math.Abs((previousStart - nextStart).TotalSeconds) > ServerSeekRestartSeconds;
    }

    public static bool TryValidateOffset(double position, double length, double endMargin, out double clamped)
    {
        clamped = 0;
        if (!double.IsFinite(position) || !double.IsFinite(length) || length <= endMargin)
            return false;

        if (position < 0 || position >= length - endMargin)
            return false;

        clamped = position;
        return true;
    }

    public static double ResolveInitialOffset(double? liveSourcePosition, double fallbackPosition, double length)
    {
        if (liveSourcePosition is { } live && TryValidateOffset(live, length, EndMarginSeconds, out var validLive))
            return validLive;

        return fallbackPosition;
    }

    public static bool UpdateSevereDrift(
        double actualPosition,
        double referencePosition,
        double length,
        ref int driftStrikes)
    {
        if (!double.IsFinite(actualPosition) ||
            !TryValidateOffset(referencePosition, length, DriftEndMarginSeconds, out var validRef))
        {
            driftStrikes = 0;
            return false;
        }

        if (Math.Abs(actualPosition - validRef) <= SevereDriftSeconds)
        {
            driftStrikes = 0;
            return false;
        }

        driftStrikes++;
        if (driftStrikes < RequiredDriftStrikes)
            return false;

        driftStrikes = 0;
        return true;
    }
}
