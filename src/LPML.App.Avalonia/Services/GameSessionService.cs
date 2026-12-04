using System.Diagnostics;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Views;
using LPML.Core;
using LPML.Core.Instances;
using LPML.Core.Launch;

namespace LPML.App.Avalonia.Services;

/// <summary>运行中的游戏会话（给界面列表用，不持有进程对象）。</summary>
public sealed class GameSessionInfo
{
    public string Id { get; set; } = "";
    public string InstanceName { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public int Pid { get; set; }
    public string DetailText => "PID " + Pid;
}

/// <summary>
/// 全局游戏会话：允许多个实例同时运行，每个会话单独登记、单独结束。
/// 与 WPF 版同一套逻辑，只把 UI 调度换成 Avalonia。
/// </summary>
public sealed class GameSessionService
{
    private const string StateFileName = "running-game.json";

    private sealed class Session
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string InstanceName = "";
        public string InstanceId = "";
        public GameProcess? Owned;
        public Process? External;
        public int Pid;
        public long StartTicks;
        public bool KilledByUser;
    }

    private readonly object _sync = new();
    private readonly string _stateFile;
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _killedFlags = new(StringComparer.Ordinal);
    private bool _lastKilledByUser;

    public GameSessionService(LauncherContext context)
    {
        _stateFile = Path.Combine(context.Paths.ConfigDirectory, StateFileName);
    }

    public bool IsRunning => Snapshot().Count > 0;
    public bool IsBusy => false;
    public bool KilledByUser { get { lock (_sync) return _lastKilledByUser; } }
    public string InstanceName => Snapshot().FirstOrDefault()?.InstanceName ?? "";
    public int RunningCount => Snapshot().Count;

    /// <summary>运行状态变化（true = 还有游戏在跑）。事件已封送到 UI 线程。</summary>
    public event EventHandler<bool>? RunningChanged;

    /// <summary>当前运行中的会话快照；顺带清掉已经退出的会话。</summary>
    public List<GameSessionInfo> Snapshot()
    {
        List<GameSessionInfo> result;
        var changed = false;
        lock (_sync)
        {
            foreach (var dead in _sessions.Values.Where(s => !Alive(s)).ToList())
            {
                _sessions.Remove(dead.Id);
                changed = true;
            }
            result = _sessions.Values.Select(s => new GameSessionInfo
            {
                Id = s.Id,
                InstanceName = s.InstanceName,
                InstanceId = s.InstanceId,
                Pid = s.Pid
            }).ToList();
        }
        if (changed) WriteState();
        return result;
    }

    private static bool Alive(Session s)
    {
        try
        {
            if (s.Owned is not null) return s.Owned.IsRunning;
            if (s.External is not null) return !s.External.HasExited;
        }
        catch { }
        return false;
    }

    public bool TryBeginLaunch() => true;
    public void CancelLaunch() { }

    public void NotifyAlreadyRunning()
    {
        var count = RunningCount;
        if (count <= 0) return;
        var title = Lang.T("String.Msg.Game.AlreadyRunningTitle");
        var message = Lang.F("String.Msg.Game.RunningCount", count);
        Notice.Info(title, message);
    }

    /// <summary>启动成功后登记进程，返回会话 Id（结束某个实例时要用它）。</summary>
    public string Register(GameProcess process, GameInstance instance)
    {
        var session = new Session
        {
            InstanceName = instance.Name,
            InstanceId = instance.Id,
            Owned = process
        };

        try { session.Pid = process.ProcessId ?? 0; }
        catch { }
        if (session.Pid > 0)
        {
            try
            {
                using var native = Process.GetProcessById(session.Pid);
                session.StartTicks = native.StartTime.Ticks;
            }
            catch { /* 拿不到启动时间就退化为只认 PID + 进程名 */ }
        }

        lock (_sync)
        {
            _sessions[session.Id] = session;
            _killedFlags[session.Id] = false;
            _lastKilledByUser = false;
        }

        process.Exited += (_, _) => OnGameExited(session.Id);
        WriteState();
        Raise(true);
        return session.Id;
    }

    public bool WasKilledByUser(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId)) return false;
        lock (_sync) return _killedFlags.TryGetValue(sessionId, out var v) && v;
    }

    /// <summary>结束指定的一个会话（含子进程），不影响其它正在运行的实例。</summary>
    public bool Kill(string sessionId)
    {
        Session? session;
        lock (_sync)
        {
            if (!_sessions.TryGetValue(sessionId, out session)) return false;
            session.KilledByUser = true;
            _killedFlags[sessionId] = true;
            _lastKilledByUser = true;
        }

        var killed = false;
        if (session.Owned is not null)
        {
            try { session.Owned.Kill(); killed = true; }
            catch (Exception ex) { Log.Warn("Launch", Lang.F("String.Msg.Game.KillFailed", ex.Message)); }
        }
        else if (session.External is not null)
        {
            try { session.External.Kill(true); killed = true; }
            catch (Exception ex) { Log.Warn("Launch", Lang.F("String.Msg.Game.KillFailed", ex.Message)); }
        }

        Log.Info("Launch", Lang.F("String.Msg.Game.SessionClosed", session.InstanceName));
        lock (_sync) _sessions.Remove(sessionId);
        WriteState();
        Raise(Snapshot().Count > 0);
        return killed;
    }

    public bool KillRunning()
    {
        var ids = Snapshot().Select(x => x.Id).ToList();
        var killed = false;
        foreach (var id in ids) killed |= Kill(id);
        return killed;
    }

    private void OnGameExited(string sessionId)
    {
        lock (_sync) _sessions.Remove(sessionId);
        WriteState();
        Raise(Snapshot().Count > 0);
    }

    /// <summary>启动器重启后恢复状态：进程还活着且确实是 java 就认为游戏在跑。</summary>
    public void Restore()
    {
        try
        {
            if (!File.Exists(_stateFile)) return;
            var lines = File.ReadAllLines(_stateFile);
            var restored = 0;
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split('|');
                if (parts.Length < 1 || !int.TryParse(parts[0], out var pid) || pid <= 0) continue;

                try
                {
                    var process = Process.GetProcessById(pid);
                    var name = process.ProcessName;
                    if (!name.StartsWith("java", StringComparison.OrdinalIgnoreCase) || process.HasExited) continue;

                    long ticks = 0;
                    if (parts.Length > 1 && long.TryParse(parts[1], out ticks) && ticks > 0
                        && process.StartTime.Ticks != ticks) continue;

                    var session = new Session
                    {
                        InstanceName = parts.Length > 2 ? parts[2] : "",
                        InstanceId = parts.Length > 3 ? parts[3] : "",
                        External = process,
                        Pid = pid,
                        StartTicks = ticks
                    };

                    process.EnableRaisingEvents = true;
                    process.Exited += (_, _) => OnGameExited(session.Id);
                    lock (_sync)
                    {
                        _sessions[session.Id] = session;
                        _killedFlags[session.Id] = false;
                    }
                    restored++;
                    Log.Info("Launch", Lang.F("String.Msg.Game.Restored", pid, session.InstanceName));
                }
                catch { /* 单个 PID 过期或取不到信息，跳过即可 */ }
            }

            if (restored == 0) { DeleteState(); return; }
            Raise(true);
        }
        catch
        {
            DeleteState();
        }
    }

    private void WriteState()
    {
        try
        {
            List<Session> alive;
            lock (_sync) alive = _sessions.Values.Where(Alive).ToList();
            var text = string.Join(Environment.NewLine, alive.Select(s =>
                string.Join("|", s.Pid, s.StartTicks, s.InstanceName.Replace("|", " "),
                    s.InstanceId.Replace("|", " "), s.Id)));
            File.WriteAllText(_stateFile, text);
        }
        catch (Exception ex) { Log.Warn("Launch", Lang.F("String.Msg.Game.StateFailed", ex.Message)); }
    }

    private void DeleteState()
    {
        try { if (File.Exists(_stateFile)) File.Delete(_stateFile); }
        catch { }
    }

    private void Raise(bool running)
    {
        var handler = RunningChanged;
        if (handler is null) return;
        Views.Notice.Post(() => handler(this, running));
    }
}
