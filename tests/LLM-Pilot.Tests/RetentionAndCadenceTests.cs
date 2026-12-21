using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Diagnostics;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// ST02: retention of the histories and the tray/visible polling cadence. These tests pin the two
/// properties the task requires: (a) when a bound is reached the oldest entries drop out, and
/// (b) an unobserved gap is never filled in - the window simply holds fewer samples.
/// </summary>
public class RetentionAndCadenceTests
{
    // ---- BackendAvailabilityHistory retention ----

    private static BackendAvailabilitySample Sample(string id, DateTimeOffset ts, bool ok) => new()
    {
        BackendId = id,
        Timestamp = ts,
        Available = ok,
        LatencyMs = ok ? 5 : null,
    };

    [Fact]
    public void Availability_CountBound_DropsOldest()
    {
        // capacity above the implementation floor (HistoryBuffer floors at 16), so the count bound is what is measured
        var h = new BackendAvailabilityHistory(capacity: 20, maxAge: TimeSpan.FromHours(1));
        var t0 = DateTimeOffset.Now.AddSeconds(-25);
        for (int i = 0; i < 25; i++)
            h.Record(Sample("ollama", t0.AddSeconds(i), true));

        Assert.Equal(20, h.Count("ollama"));
        var kept = h.Samples("ollama", TimeSpan.FromHours(1), DateTimeOffset.Now);
        Assert.Equal(20, kept.Count);
        // oldest entries dropped: the first surviving sample is the 6th recorded one
        Assert.Equal(t0.AddSeconds(5).ToUnixTimeSeconds(), kept[0].Timestamp.ToUnixTimeSeconds());
        Assert.Equal(t0.AddSeconds(24).ToUnixTimeSeconds(), kept[^1].Timestamp.ToUnixTimeSeconds());
    }

    [Fact]
    public void Availability_CapacityFloor_IsNeverBelow16()
    {
        var h = new BackendAvailabilityHistory(capacity: 1, maxAge: TimeSpan.FromHours(1));
        var t0 = DateTimeOffset.Now;
        for (int i = 0; i < 40; i++) h.Record(Sample("ollama", t0.AddSeconds(i), true));
        Assert.Equal(16, h.Count("ollama"));
    }

    [Fact]
    public void Availability_AgeBound_DropsExpiredOnly()
    {
        var h = new BackendAvailabilityHistory(capacity: 1000, maxAge: TimeSpan.FromMinutes(5));
        var now = DateTimeOffset.Now;
        h.Record(Sample("ollama", now.AddMinutes(-30), true)); // expired
        h.Record(Sample("ollama", now.AddMinutes(-1), true));  // kept
        h.Record(Sample("ollama", now, true));                  // kept

        var kept = h.Samples("ollama", TimeSpan.FromHours(1), now);
        Assert.Equal(2, kept.Count);
        Assert.All(kept, s => Assert.True(s.Timestamp >= now.AddMinutes(-5)));
    }

    [Fact]
    public void Availability_UnobservedGap_IsNotInterpolated()
    {
        var h = new BackendAvailabilityHistory(capacity: 1000, maxAge: TimeSpan.FromHours(1));
        var t0 = DateTimeOffset.Now.AddSeconds(-60);
        h.Record(Sample("ollama", t0, true));
        h.Record(Sample("ollama", t0.AddSeconds(60), true)); // 59 s gap in between

        var kept = h.Samples("ollama", TimeSpan.FromHours(1), t0.AddSeconds(60));
        Assert.Equal(2, kept.Count); // exactly the two recorded samples, nothing filled in
        Assert.Equal(new[] { 0L, 60L }, kept.Select(s => s.Timestamp.ToUnixTimeSeconds() - t0.ToUnixTimeSeconds()));
    }

    // ---- HistoryBuffer / MetricsHistory retention ----

    [Fact]
    public void HistoryBuffer_CountBound_DropsOldest_AndNeverExceedsCapacity()
    {
        var b = new HistoryBuffer("cpu", "%", capacity: 20, maxAge: TimeSpan.FromHours(1));
        var t0 = DateTimeOffset.Now.AddSeconds(-100);
        for (int i = 0; i < 100; i++) b.Add(i, t0.AddSeconds(i));

        Assert.Equal(20, b.Count);
        var window = b.Window(TimeSpan.FromHours(1));
        Assert.Equal(20, window.Count);
        // oldest dropped: first surviving value is 80
        Assert.Equal(80.0, window[0].Value);
        Assert.Equal(99.0, window[^1].Value);
    }

    [Fact]
    public void HistoryBuffer_MissingValue_IsNotStored()
    {
        var b = new HistoryBuffer("cpu", "%", capacity: 100, maxAge: TimeSpan.FromHours(1));
        b.Add(double.NaN);
        Assert.Equal(0, b.Count);
    }

    [Fact]
    public void MetricsHistory_MissingTelemetry_IsNotInvented()
    {
        var m = new MetricsHistory();
        var t0 = DateTimeOffset.Now;
        // a snapshot with no GPU telemetry and no CPU value must not create samples
        m.Record(new HardwareSnapshot
        {
            Timestamp = t0,
            Gpus = Array.Empty<GpuSnapshot>(),
            CpuRam = new CpuRamSnapshot(),
        });
        Assert.Equal(0, m.Buffer(MetricSeriesId.GpuUtilization).Count);
        Assert.Equal(0, m.Buffer(MetricSeriesId.CpuUtilization).Count);
    }

    [Fact]
    public void MetricsHistory_CountBound_DropsOldest()
    {
        var m = new MetricsHistory();
        var t0 = DateTimeOffset.Now.AddSeconds(-4000);
        for (int i = 0; i < 4000; i++)
            m.Record(new HardwareSnapshot
            {
                Timestamp = t0.AddSeconds(i),
                Gpus = Array.Empty<GpuSnapshot>(),
                CpuRam = new CpuRamSnapshot { CpuUtilizationPercent = i },
            });

        var buf = m.Buffer(MetricSeriesId.CpuUtilization);
        Assert.True(buf.Count <= 3600);
        var window = buf.Window(TimeSpan.FromHours(1));
        // the oldest 400 samples are dropped by the count bound; wall-clock advance between
        // capturing t0 and reading the window can shift the age cutoff by a sample, so bound it
        Assert.InRange(window.Count, 3598, 3600);
        // oldest ~400 dropped; the exact survivor index can move by one with wall-clock advance
        Assert.InRange(window[0].Value, 400.0, 402.0);
    }

    // ---- Polling cadence (tray vs visible) ----

    [Fact]
    public void Cadence_Visible_ForegroundInterval()
    {
        Assert.Equal(1000, PollingCadence.BackgroundIntervalMs(visible: true, minimized: false, foregroundMs: 1000, backgroundMs: 5000));
        Assert.Equal(500, PollingCadence.UiIntervalMs(visible: true, minimized: false, visibleMs: 500, hiddenMs: 4000));
    }

    [Fact]
    public void Cadence_Hidden_UsesSlowerBackgroundInterval()
    {
        // hidden window must never poll faster than a visible one
        Assert.Equal(5000, PollingCadence.BackgroundIntervalMs(visible: false, minimized: false, foregroundMs: 1000, backgroundMs: 5000));
        Assert.Equal(4000, PollingCadence.UiIntervalMs(visible: false, minimized: false, visibleMs: 500, hiddenMs: 4000));
    }

    [Fact]
    public void Cadence_Minimized_IsNeverFasterThanVisible()
    {
        Assert.Equal(5000, PollingCadence.BackgroundIntervalMs(visible: true, minimized: true, foregroundMs: 1000, backgroundMs: 5000));
        // a background value below the foreground value is clamped up, never below it
        Assert.Equal(1000, PollingCadence.BackgroundIntervalMs(visible: false, minimized: false, foregroundMs: 1000, backgroundMs: 100));
    }

    [Fact]
    public void Cadence_IsActive_OnlyWhenVisibleAndNotMinimized()
    {
        Assert.True(PollingCadence.IsActive(true, false));
        Assert.False(PollingCadence.IsActive(false, false));
        Assert.False(PollingCadence.IsActive(true, true));
        Assert.False(PollingCadence.IsActive(false, true));
    }
}
