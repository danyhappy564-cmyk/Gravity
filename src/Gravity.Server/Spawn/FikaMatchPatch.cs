using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.Spawn;

/// <summary>
/// 2.0.5 Fika: 매치를 만들 때(/fika/raid/create) 맵 자료를 먼저 만들고, 게임이 레이드 설정(PMC·스캐브)을 보내는 것은 그 뒤다.
/// 그래서 RaidStartPatch가 읽는 레이드 설정은 지난 판 것이고, 헤드리스는 방을 연 사람의 레벨도 아직 옮겨 받지 않았다.
/// 매치 생성 요청에 든 값으로 이번 판의 진영과 레벨을 정한다. Fika를 참조하지 않고 이름으로 찾는다(없으면 걸지 않음).
/// </summary>
public class FikaMatchPatch : AbstractPatch
{
    private const string TypeName = "FikaServer.Services.MatchService";
    private static readonly ConcurrentDictionary<string, (bool Scav, string? Requester)> Pending = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> Requesters = new(StringComparer.Ordinal);

    public static Type? FindType() => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == "FikaServer").Select(a => a.GetType(TypeName, false)).FirstOrDefault(t => t != null);

    protected override MethodBase GetTargetMethod() =>
        FindType()?.GetMethod("CreateMatch", BindingFlags.Instance | BindingFlags.Public)
        ?? throw new MissingMethodException(TypeName, "CreateMatch");

    [PatchPrefix]
    public static void Prefix(object __instance, object __0, MongoId __1)
    {
        try
        {
            var id = __1.ToString();
            var requester = RequesterOf(__instance, __1);
            if (requester != null) Requesters[id] = requester; else Requesters.TryRemove(id, out _);
            if (__0.GetType().GetProperty("Settings")?.GetValue(__0) is RaidSettings { Side: { } side })
                Pending[id] = (side == SideType.Savage, requester);
            else Pending.TryRemove(id, out _);
        }
        catch { /* Fika 모양이 바뀌면 예전처럼 저장된 레이드 설정과 헤드리스 자신의 레벨을 쓴다 */ }
    }

    /// <summary>이 세션의 매치 생성 요청에 든 진영(스캐브면 true). 한 번 읽으면 지운다. 없으면 null.</summary>
    public static bool? TakeScav(string sessionId) => Pending.TryRemove(sessionId, out var p) ? p.Scav : null;

    /// <summary>헤드리스면 방을 연 사람의 세션, 아니면 그대로.</summary>
    public static string LevelSession(string sessionId) => Requesters.GetValueOrDefault(sessionId, sessionId);

    /// <summary>MatchService가 쥔 HeadlessService.HeadlessClients[세션].RequesterSessionID. 헤드리스가 아니면 null.</summary>
    private static string? RequesterOf(object match, MongoId session)
    {
        for (var t = match.GetType(); t != null; t = t.BaseType)
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (f.FieldType.Name != "HeadlessService") continue;
                if (f.FieldType.GetProperty("HeadlessClients")?.GetValue(f.GetValue(match)) is not IDictionary clients || !clients.Contains(session)) return null;
                var c = clients[session];
                return c?.GetType().GetProperty("RequesterSessionID")?.GetValue(c) as string is { Length: > 0 } r ? r : null;
            }
        return null;
    }
}
