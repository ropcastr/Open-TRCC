using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace WatercoolerLcd.App.Services;

public sealed record AutoProfileRule(string ProcessName, string TargetTheme);

internal sealed class AutoProfileService : IDisposable
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private readonly System.Threading.Timer _pollTimer;
    private readonly object _sync = new();
    private IReadOnlyList<AutoProfileRule> _rules = Array.Empty<AutoProfileRule>();
    private AutoProfileRule? _activeRule;
    private bool _isDisposed;

    public event Action<AutoProfileRule?>? ActiveRuleChanged;

    public AutoProfileService()
    {
        _pollTimer = new System.Threading.Timer(PollForegroundProcess, null, 2000, 2000);
    }

    public void UpdateRules(IReadOnlyList<AutoProfileRule>? rules)
    {
        lock (_sync)
        {
            _rules = rules ?? Array.Empty<AutoProfileRule>();
        }
    }

    public static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        string trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }
        return trimmed;
    }

    public static AutoProfileRule? MatchRule(string? activeProcessName, IReadOnlyList<AutoProfileRule> rules)
    {
        string normalizedActive = NormalizeProcessName(activeProcessName);
        if (string.IsNullOrEmpty(normalizedActive) || rules.Count == 0)
        {
            return null;
        }

        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (string.Equals(NormalizeProcessName(rule.ProcessName), normalizedActive, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }
        return null;
    }

    private void PollForegroundProcess(object? state)
    {
        if (_isDisposed) return;

        IReadOnlyList<AutoProfileRule> snapshot;
        lock (_sync)
        {
            snapshot = _rules;
        }

        if (snapshot.Count == 0)
        {
            if (_activeRule != null)
            {
                _activeRule = null;
                ActiveRuleChanged?.Invoke(null);
            }
            return;
        }

        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return;

            using var proc = Process.GetProcessById((int)pid);
            var matched = MatchRule(proc.ProcessName, snapshot);
            if (!Equals(matched, _activeRule))
            {
                _activeRule = matched;
                ActiveRuleChanged?.Invoke(matched);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _pollTimer.Dispose();
    }
}
