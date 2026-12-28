using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gravity.Core;

public sealed record LoadResult(bool Ok, string? Error);
public sealed record SaveResult(bool Ok, string? Error, List<string> Clamped);

/// <summary>설정 파일 하나(웹 state 전체)를 읽고 저장한다. 저장은 임시 파일 → 교체, 백업 5개.</summary>
public sealed class GravityConfigStore(string configFile, string backupDir)
{
    private const int MaxBackups = 5;
    private readonly object _lock = new();
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public JsonNode? RawState { get; private set; }
    public GravityConfig Current { get; private set; } = ConfigModel.Default();
    public string? LoadWarning { get; private set; }
    /// <summary>저장 판 번호: 서버가 켜질 때 1, 저장에 성공할 때마다 +1. 웹이 다른 창의 저장을 덮어쓰지 않게 비교한다(StateRev).</summary>
    public long Rev { get; private set; } = 1;

    public LoadResult Load()
    {
        lock (_lock)
        {
            if (!File.Exists(configFile)) { RawState = null; Current = ConfigModel.Default(); return new LoadResult(true, null); }
            try
            {
                var root = JsonNode.Parse(File.ReadAllText(configFile, Encoding.UTF8));
                RawState = root?["state"] ?? throw new JsonException("state 칸이 없습니다");
                Current = ConfigModel.FromState(RawState, []);
                return new LoadResult(true, null);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(backupDir);
                var broken = Path.Combine(backupDir, $"broken-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
                File.Move(configFile, broken);
                RawState = null;
                Current = ConfigModel.Default();
                LoadWarning = L.T($"설정 파일이 깨져 기본값으로 시작했습니다. 원래 파일: {broken} ({ex.Message})", $"Settings file was broken; started with defaults. Original file: {broken} ({ex.Message})");
                return new LoadResult(false, LoadWarning);
            }
        }
    }

    public SaveResult Save(JsonNode state)
    {
        if (state is not JsonObject) return new SaveResult(false, "state는 JSON 객체여야 합니다", []);
        state = state.DeepClone();
        lock (_lock) SeasonBackport.KeepHidden(RawState as JsonObject, (JsonObject)state);
        var clamped = new List<string>();
        var cfg = ConfigModel.FromState(state, clamped);
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configFile)!);
            Directory.CreateDirectory(backupDir);
            if (File.Exists(configFile))
            {
                File.Copy(configFile, Path.Combine(backupDir, $"gravity-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.json"), true);
                foreach (var old in Directory.GetFiles(backupDir, "gravity-*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(MaxBackups))
                    File.Delete(old);
            }
            var doc = new JsonObject
            {
                ["format"] = "gravity-config",
                ["version"] = 1,
                ["saved"] = DateTime.Now.ToString("s"),
                ["state"] = state.DeepClone()
            };
            var tmp = configFile + ".tmp";
            File.WriteAllText(tmp, doc.ToJsonString(Pretty), new UTF8Encoding(false));
            File.Move(tmp, configFile, true);
            RawState = state.DeepClone();
            Current = cfg;
            LoadWarning = null;
            Rev++;
        }
        return new SaveResult(true, null, clamped);
    }
}

/// <summary>저장 판 번호 비교(설계 6.2-6). 웹이 보낸 판이 없으면(옛 화면·스크립트) 그대로 저장한다.</summary>
public static class StateRev
{
    public static bool Conflict(long? client, long server, bool force) => !force && client is { } c && c != server;
}
