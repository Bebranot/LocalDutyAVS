// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Shared._Duty.Tank.Boombox;
using NUnit.Framework;

namespace Content.Tests.Shared._Duty;

/// <summary>
/// _Duty: модульные тесты логики непрерывного воспроизведения бумбокса Т-90М.
/// </summary>
[TestFixture, Parallelizable]
public sealed class DutyTankBoomboxTest
{
    [Test]
    public void ShouldRestartForStartShiftIgnoresMinorRounding()
    {
        var baseStart = TimeSpan.FromSeconds(100);
        Assert.Multiple(() =>
        {
            Assert.That(DutyTankBoomboxSync.ShouldRestartForStartShift(baseStart, baseStart + TimeSpan.FromSeconds(0.05)), Is.False);
            Assert.That(DutyTankBoomboxSync.ShouldRestartForStartShift(baseStart, baseStart + TimeSpan.FromSeconds(0.18)), Is.False);
            Assert.That(DutyTankBoomboxSync.ShouldRestartForStartShift(baseStart, baseStart + TimeSpan.FromSeconds(0.25)), Is.False);
            Assert.That(DutyTankBoomboxSync.ShouldRestartForStartShift(baseStart, baseStart + TimeSpan.FromSeconds(0.30)), Is.True);
            Assert.That(DutyTankBoomboxSync.ShouldRestartForStartShift(baseStart, baseStart - TimeSpan.FromSeconds(1.2)), Is.True);
        });
    }

    [Test]
    public void SevereDriftDoesNotTriggerOnJitterOrSingleSpike()
    {
        var strikes = 0;
        const double length = 180.0;

        Assert.Multiple(() =>
        {
            // Обычный сетевой джиттер / сдвиг предсказания не вызывает перемотку.
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(40.0, 40.3, length, ref strikes), Is.False);
            Assert.That(strikes, Is.EqualTo(0));

            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(40.0, 41.2, length, ref strikes), Is.False);
            Assert.That(strikes, Is.EqualTo(0));

            // Одиночный скачок тоже не рвёт звук.
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(40.0, 42.0, length, ref strikes), Is.False);
            Assert.That(strikes, Is.EqualTo(1));

            // Восстановление на следующей проверке сбрасывает счётчик.
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(42.0, 42.1, length, ref strikes), Is.False);
            Assert.That(strikes, Is.EqualTo(0));

            // Два подряд подтверждённых сильных рассинхрона — восстанавливаем позицию.
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(40.0, 42.5, length, ref strikes), Is.False);
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(40.5, 43.5, length, ref strikes), Is.True);
            Assert.That(strikes, Is.EqualTo(0));
        });
    }

    [Test]
    public void SevereDriftIgnoresEndOfTrackAndInvalidValues()
    {
        var strikes = 1;
        Assert.Multiple(() =>
        {
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(179.0, 179.7, 180.0, ref strikes), Is.False);
            Assert.That(strikes, Is.EqualTo(0));

            strikes = 1;
            Assert.That(DutyTankBoomboxSync.UpdateSevereDrift(double.NaN, 50.0, 180.0, ref strikes), Is.False);
            Assert.That(strikes, Is.EqualTo(0));
        });
    }

    [Test]
    public void ResolveInitialOffsetPrefersValidLiveSourcePosition()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DutyTankBoomboxSync.ResolveInitialOffset(42.5, 43.1, 180.0), Is.EqualTo(42.5));
            Assert.That(DutyTankBoomboxSync.ResolveInitialOffset(-1.0, 43.1, 180.0), Is.EqualTo(43.1));
            Assert.That(DutyTankBoomboxSync.ResolveInitialOffset(179.95, 43.1, 180.0), Is.EqualTo(43.1));
            Assert.That(DutyTankBoomboxSync.ResolveInitialOffset(null, 43.1, 180.0), Is.EqualTo(43.1));
        });
    }
}
