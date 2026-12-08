using BoardGames.GhostLantern;
using BoardGames.GhostLantern.Online;
using BoardGames.Net;
using BoardGames.Server.Games;
using NUnit.Framework;

namespace BoardGames.Server.Tests;

/// <summary>
/// ゴースト・ランタンの多人数の部屋（3〜5 人。仕組みはゴースト・ジュエルと同じ GameServer.Table.cs）。
/// ブラウザ側は Unity と同じ OnlineMatch（com.boardpia.ghostlantern）を使う。
/// </summary>
public class LanternTableTests
{
    const string Game = GhostLanternEngine.GameId;

    InMemoryStore _store = null!;
    FakePush _push = null!;
    GameServer _server = null!;
    readonly DateTimeOffset _now = new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

    [SetUp]
    // 毎回、メモリの保存先・送信先・サーバーを作り直す
    public void SetUp()
    {
        _store = new InMemoryStore();
        _push = new FakePush();
        _server = new GameServer(_store, _push, GameRegistry.Default(), new Random(7), () => _now, verifier: new FakeVerifier());
    }

    // テスト用のブラウザを 1 つつなぐ（user を渡すとログイン済み）
    FakeClient Client(string id, string? user = null)
    {
        var c = new FakeClient(_server, _push, id);
        if (user != null) c.Send(LobbyProtocol.Auth(FakeVerifier.TokenFor(user)));
        return c;
    }

    // 最後に知らされた自分の席
    static int SeatOf(FakeClient c) => c.Lobby.Last(l => l.Kind == LobbyMessageKind.Joined || l.Kind == LobbyMessageKind.Resumed).Seat;

    // 最後に届いた局面のメッセージ
    static string LastSnapshot(FakeClient c) => c.Received.Last(m => m.StartsWith("S|", StringComparison.Ordinal));

    List<FakeClient> StartedTable(int n, params string?[] users)
    {
        var clients = new List<FakeClient>();
        for (int i = 0; i < n; i++)
        {
            var c = Client("P" + i, i < users.Length ? users[i] : null);
            c.Send(LobbyProtocol.Quick(Game));
            clients.Add(c);
        }
        if (n < LanternLogic.MaxPlayers) clients[0].Send(LobbyProtocol.Start());
        return clients;
    }

    // 各ブラウザに、自分の席のオンライン対局を作る
    static Dictionary<FakeClient, OnlineMatch> Matches(IEnumerable<FakeClient> clients)
    {
        var matches = new Dictionary<FakeClient, OnlineMatch>();
        foreach (var c in clients)
        {
            var m = new OnlineMatch(c, SeatOf(c));
            c.Deliver(LastSnapshot(c));
            matches[c] = m;
        }
        return matches;
    }

    /// <summary>手番の人が CPU と同じ考え方で指して、最後まで進める。</summary>
    static void PlayOut(Dictionary<FakeClient, OnlineMatch> matches, int seed)
    {
        var cpu = new LanternCpu(new Random(seed));
        for (int i = 0; i < 20000; i++)
        {
            var any = matches.Values.First();
            if (any.Snapshot.Result.IsOver) return;
            var mover = matches.Values.Single(m => m.LocalPlayer == any.Snapshot.CurrentPlayer);
            Assert.IsTrue(mover.Snapshot.View.IsMyTurn);
            int before = mover.Snapshot.Ply;
            mover.SubmitLocalMove(cpu.ChooseMove(mover.Snapshot.View));
            Assert.Greater(mover.Snapshot.Ply, before, "サーバーが手を受け付けた");
        }
        Assert.Fail("終局しなかった");
    }

    [Test]
    // 3 人いれば始められ、5 人そろうと自動で始まる
    public void ThreePlayers_CanStart_AndFiveStartAutomatically()
    {
        var three = StartedTable(3);
        var m = Matches(three);
        Assert.AreEqual(3, m[three[0]].Snapshot.PlayerCount, "3 人でホストが始められる");

        var five = new List<FakeClient>();
        for (int i = 0; i < 5; i++)
        {
            var c = Client("Q" + i);
            c.Send(LobbyProtocol.Quick(Game));
            five.Add(c);
        }
        Assert.IsTrue(five.All(c => c.Received.Any(r => r.StartsWith("S|", StringComparison.Ordinal))), "5 人で自動で始まる");
        Assert.AreEqual(5, Matches(five)[five[4]].Snapshot.PlayerCount);
    }

    [Test]
    // 2 人では始められない
    public void TwoPlayers_CannotStart()
    {
        var a = Client("A");
        var b = Client("B");
        a.Send(LobbyProtocol.Quick(Game));
        b.Send(LobbyProtocol.Quick(Game));
        a.Send(LobbyProtocol.Start());
        Assert.IsTrue(a.Lobby.Any(l => l.Kind == LobbyMessageKind.Error && l.ErrorCode == LobbyErrors.NotEnoughPlayers));
        Assert.IsFalse(a.Received.Any(r => r.StartsWith("S|", StringComparison.Ordinal)));
    }

    // 最後まで遊ぶとルールの順位が付き、全員のレートが動く
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void FullGame_RanksByRules_AndMovesEveryRating(int n)
    {
        var users = Enumerable.Range(0, n).Select(i => "user" + i).ToArray();
        var p = StartedTable(n, users);
        var m = Matches(p);
        PlayOut(m, n);

        var result = _store.Results.Single();
        Assert.AreEqual(Game, result.Game);
        var ranks = m[p[0]].Snapshot.View.Ranking();
        for (int s = 0; s < n; s++)
            Assert.AreEqual(ranks.Count(r => r < ranks[s]), result.Ranks![s], "ルールの順位");
        Assert.AreEqual(0, result.Ranks![m[p[0]].Snapshot.Result.Winner], "勝った人が 1 位");
        Assert.IsNotNull(result.RatingDeltas, "ランダムマッチでログインした人が 2 人以上: レートが動く");
        foreach (var c in p) Assert.IsTrue(c.Lobby.Any(l => l.Kind == LobbyMessageKind.Rated), "全員に新しいレート");
        Assert.IsTrue(m.Values.All(x => x.Snapshot.Result.IsOver));
    }

    // ほかの人の手元と、伏せた山の中身は届かない
    [Test]
    public void HandsAndFaceDownStacks_StayHidden()
    {
        var p = StartedTable(3);
        var m = Matches(p);
        var first = p.Single(c => m[c].Snapshot.View.IsMyTurn);
        int seat = m[first].LocalPlayer;
        m[first].SubmitLocalMove(LanternMove.Place((int)Tile.Ghost));
        foreach (var (client, match) in m)
        {
            client.Deliver(LastSnapshot(client));
            var v = match.Snapshot.View;
            Assert.AreEqual(1, v.Stack(seat).Count, "伏せたことは全員に見える");
            for (int o = 0; o < 3; o++)
                if (o != match.LocalPlayer)
                {
                    Assert.IsTrue(v.Masked.Players[o].Hand.All(t => t == -1), "ほかの人の手元は届かない");
                    Assert.IsTrue(v.Stack(o).All(t => t == -1), "ほかの人の伏せた山は届かない");
                }
            if (client == first) Assert.AreEqual((int)Tile.Ghost, v.Stack(seat)[0], "自分の山は自分に見える");
        }
    }

    [Test]
    // 途中で抜けると CPU が席を代わり、抜けた人は最下位
    public void LeavingMidGame_HandsTheSeatToTheCpu_AndTheLeaverIsLast()
    {
        var p = StartedTable(3, "a", "b", "c");
        var m = Matches(p);
        var leaver = p.First(c => SeatOf(c) == 2);
        leaver.Send(LobbyProtocol.Leave());
        var stay = p.Where(c => c != leaver).ToList();
        foreach (var c in stay) Assert.IsTrue(c.Lobby.Any(l => l.Kind == LobbyMessageKind.CpuSeat && l.Seat == 2));
        m.Remove(leaver);
        foreach (var c in stay) c.Deliver(LastSnapshot(c));
        PlayOut(m, 11);

        var result = _store.Results.Single();
        Assert.AreEqual(2, result.Ranks![2], "抜けた人は最下位");
        Assert.AreEqual(1, _store.Stats("c", Game)!.Losses);
    }

    [Test]
    // 全員抜けると CPU だけで最後まで進む
    public void EveryoneLeaving_FinishesTheGameWithCpus()
    {
        var p = StartedTable(3);
        foreach (var c in p) c.Send(LobbyProtocol.Leave());
        Assert.AreEqual(1, _store.Results.Count, "全員 CPU で最後まで進み、結果が残る");
        Assert.AreEqual(0, _store.MatchCount);
    }

    [Test]
    // 壊れた手・手番でない人の手は断る
    public void GarbageMove_IsRejected()
    {
        var p = StartedTable(3);
        var m = Matches(p);
        var mover = p.Single(c => m[c].Snapshot.View.IsMyTurn);
        int ply = m[mover].Snapshot.Ply;
        mover.Send("M|1|not-a-move");
        mover.Send("M|1|9|0");
        mover.Send("M|1|1|1"); // 最初の 1 枚の段階では宣言できない
        var other = p.First(c => c != mover);
        other.Send(LanternNetProtocol.EncodeMove(LanternMove.Place((int)Tile.Lamp))); // 手番でない人の手
        Assert.AreEqual(ply, m[mover].Snapshot.Ply);
    }
}
