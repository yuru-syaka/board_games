using BoardGames.Net;
using BoardGames.Server.Games;
using BoardGames.Vanish;
using BoardGames.Vanish.Online;
using NUnit.Framework;

namespace BoardGames.Server.Tests;

/// <summary>
/// サーバーの中身（GameServer）を、AWS の代わりにメモリ上の保存先・送信先で動かして確かめる。
/// ブラウザ側は Unity と同じ OnlineMatch（サーバー対戦のゲスト）を使う。
/// </summary>
public class GameServerTests
{
    InMemoryStore _store = null!;
    FakePush _push = null!;
    GameServer _server = null!;
    DateTimeOffset _now = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    [SetUp]
    // 毎回、メモリの保存先・送信先・サーバーを作り直す
    public void SetUp()
    {
        _store = new InMemoryStore();
        _push = new FakePush();
        _server = new GameServer(_store, _push, GameRegistry.Default(), new Random(1234), () => _now);
    }

    FakeClient Client(string id) => new FakeClient(_server, _push, id);

    /// <summary>2 人をランダムマッチで組ませる（a が席 0、b が席 1）。</summary>
    (FakeClient a, FakeClient b) QuickPair()
    {
        var a = Client("A");
        var b = Client("B");
        a.Send(LobbyProtocol.Quick("vanish"));
        b.Send(LobbyProtocol.Quick("vanish"));
        return (a, b);
    }

    // ブラウザの席のオンライン対局を作る
    static OnlineMatch MatchFor(FakeClient client) => new OnlineMatch(client, client.Lobby.First(l => l.Kind == LobbyMessageKind.Joined).Seat);

    // ---------- ロビー ----------

    // ランダムマッチで 2 人が組み、対局が始まる
    [Test]
    public void QuickMatch_PairsTwoPlayersAndStartsTheGame()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Quick("vanish"));
        var first = a.Lobby.Single(l => l.Kind == LobbyMessageKind.Joined);
        Assert.AreEqual(0, first.Seat);
        Assert.IsFalse(first.OpponentPresent);
        Assert.AreEqual(LobbyMessageKind.Token, a.LastLobby!.Value.Kind, "席の合言葉が届く");
        Assert.IsTrue(_store.HasQueue("vanish"));

        var b = Client("B");
        b.Send(LobbyProtocol.Quick("vanish"));
        var joined = b.Lobby.Single(l => l.Kind == LobbyMessageKind.Joined);
        Assert.AreEqual(1, joined.Seat);
        Assert.IsTrue(joined.OpponentPresent);
        Assert.IsTrue(a.Lobby.Any(l => l.Kind == LobbyMessageKind.OpponentJoined));
        Assert.IsFalse(_store.HasQueue("vanish"));

        // 両者に同じ初期局面（完全情報）
        var snapA = a.Received.Last(m => m.StartsWith("S|"));
        var snapB = b.Received.Last(m => m.StartsWith("S|"));
        Assert.AreEqual(snapA, snapB);
        Assert.IsTrue(VanishNetProtocol.TryDecodeSnapshot(snapA, out var state));
        Assert.AreEqual(0, state.Ply);
    }

    // 最後まで、両者が同じ局面を見る
    [Test]
    public void FullGame_BothClientsSeeTheSameStatesUntilTheEnd()
    {
        var (a, b) = QuickPair();
        var ma = MatchFor(a);
        var mb = MatchFor(b);
        // OnlineMatch は作ったあとに届いた局面から追うので、初期局面をもう一度もらうために作り直す代わりに直接入れる
        a.Deliver(a.Received.Last(l => l.StartsWith("S|")));
        b.Deliver(b.Received.Last(l => l.StartsWith("S|")));
        Assert.AreEqual(0, ma.LocalPlayer);
        Assert.AreEqual(1, mb.LocalPlayer);

        var rules = new VanishRules();
        var rng = new Random(7);
        int guard = 0;
        while (!ma.State.Result.IsOver && guard++ < 200)
        {
            var mover = ma.State.CurrentPlayer == 0 ? ma : mb;
            var other = mover == ma ? mb : ma;
            Assert.IsFalse(other.SubmitMove(rules.GetLegalMoves(other.State)[0]), "相手の番には打てない");
            var moves = rules.GetLegalMoves(mover.State);
            Assert.IsTrue(mover.SubmitMove(moves[rng.Next(moves.Count)]));
            Assert.AreEqual(VanishNetProtocol.EncodeSnapshot(ma.State), VanishNetProtocol.EncodeSnapshot(mb.State));
        }
        Assert.IsTrue(ma.State.Result.IsOver);
        Assert.IsTrue(mb.State.Result.IsOver);
    }

    // ルームコードで作って入れ、入ったらコードは返される
    [Test]
    public void CodeRoom_CreateJoinAndCodeIsReleased()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Create("vanish"));
        var created = a.Lobby.Single(l => l.Kind == LobbyMessageKind.Joined);
        Assert.AreEqual(LobbyMessageKind.Joined, created.Kind);
        Assert.IsTrue(LobbyProtocol.IsRoomCode(created.Code));
        Assert.IsTrue(_store.HasCode("vanish", created.Code));
        Assert.IsFalse(_store.HasQueue("vanish"), "ルームコードの部屋はランダムマッチに出さない");

        var b = Client("B");
        b.Send(LobbyProtocol.Join("vanish", created.Code));
        var joinedB = b.Lobby.Single(l => l.Kind == LobbyMessageKind.Joined);
        Assert.AreEqual(1, joinedB.Seat);
        Assert.AreEqual(created.Code, joinedB.Code);
        Assert.IsTrue(b.Received.Last(m => m.StartsWith("S|")).StartsWith("S|"));
        Assert.IsFalse(_store.HasCode("vanish", created.Code), "そろったらコードを返す");

        var c = Client("C");
        c.Send(LobbyProtocol.Join("vanish", created.Code));
        Assert.AreEqual(LobbyErrors.RoomNotFound, c.LastLobby!.Value.ErrorCode);
    }

    // 知らないコードは「見つからない」
    [Test]
    public void Join_UnknownCode_IsRoomNotFound()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Join("vanish", "0000"));
        Assert.AreEqual(LobbyErrors.RoomNotFound, a.LastLobby!.Value.ErrorCode);
    }

    // 知らないゲームや壊れたメッセージは断る
    [Test]
    public void UnknownGameAndBrokenMessages_AreRejected()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Quick("chess"));
        Assert.AreEqual(LobbyErrors.UnknownGame, a.LastLobby!.Value.ErrorCode);
        a.Send("@quick|Vanish!");
        Assert.AreEqual(LobbyErrors.BadRequest, a.LastLobby!.Value.ErrorCode);
        a.Send("M|1|4"); // 対局に入っていない手は無視
        Assert.AreEqual(0, _store.MatchCount);
    }

    // 合図には返事をする
    [Test]
    public void Ping_IsAnsweredWithPong()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Ping());
        Assert.AreEqual(LobbyMessageKind.Pong, a.LastLobby!.Value.Kind);
    }

    // ---------- 対局 ----------

    // 不正な手・手番違いの手は、送った人にだけ局面を送り直す
    [Test]
    public void IllegalOrOutOfTurnMove_ResendsTheCurrentStateOnlyToTheSender()
    {
        var (a, b) = QuickPair();
        VanishNetProtocol.TryDecodeSnapshot(a.Received.Last(m => m.StartsWith("S|")), out var state);
        var waiting = state.CurrentPlayer == 0 ? b : a;
        var moving = waiting == a ? b : a;
        int before = moving.Received.Count;

        waiting.Send("M|1|4");
        Assert.AreEqual(VanishNetProtocol.EncodeSnapshot(state), waiting.Received.Last(), "今の局面を送り直す");
        Assert.AreEqual(before, moving.Received.Count, "相手には何も送らない");

        waiting.Send("M|1|99"); // 盤の外
        Assert.AreEqual(VanishNetProtocol.EncodeSnapshot(state), waiting.Received.Last());
    }

    // ほかの書き込みが先に入ったら、手をやり直す
    [Test]
    public void Move_RetriesWhenAnotherWriteWinsTheRace()
    {
        var (a, b) = QuickPair();
        VanishNetProtocol.TryDecodeSnapshot(a.Received.Last(m => m.StartsWith("S|")), out var state);
        var moving = state.CurrentPlayer == 0 ? a : b;

        _store.FailNextMatchWrites = 2;
        moving.Send(VanishNetProtocol.EncodeMove(new VanishRules().GetLegalMoves(state)[0]));
        Assert.IsTrue(VanishNetProtocol.TryDecodeSnapshot(a.Received.Last(m => m.StartsWith("S|")), out var after));
        Assert.AreEqual(1, after.Ply);
    }

    // 両者が希望すると再戦が始まる
    [Test]
    public void Rematch_StartsANewGameWhenBothAsk()
    {
        var (a, b) = QuickPair();
        var ma = MatchFor(a);
        var mb = MatchFor(b);
        a.Deliver(a.Received.Last(l => l.StartsWith("S|")));
        b.Deliver(b.Received.Last(l => l.StartsWith("S|")));
        var rules = new VanishRules();
        while (!ma.State.Result.IsOver)
        {
            var mover = ma.State.CurrentPlayer == 0 ? ma : mb;
            mover.SubmitMove(rules.GetLegalMoves(mover.State)[0]);
        }

        ma.RequestRematch();
        Assert.IsTrue(ma.LocalWantsRematch);
        Assert.IsTrue(mb.OpponentWantsRematch, "相手に再戦の希望が届く");
        Assert.IsTrue(ma.State.Result.IsOver, "片方だけでは始まらない");

        mb.RequestRematch();
        Assert.AreEqual(0, ma.State.Ply);
        Assert.AreEqual(0, mb.State.Ply);
        Assert.IsFalse(ma.LocalWantsRematch || ma.OpponentWantsRematch || mb.LocalWantsRematch || mb.OpponentWantsRematch);
    }

    // 対局中の再戦の希望は無視する
    [Test]
    public void Rematch_DuringAGame_IsIgnored()
    {
        var (a, b) = QuickPair();
        int before = b.Received.Count;
        a.Send("R|1");
        Assert.AreEqual(before, b.Received.Count);
    }

    // ---------- 退出・切断 ----------

    // 抜けると相手に知らせ、部屋を閉じる
    [Test]
    public void Leave_TellsTheOpponentAndClosesTheRoom()
    {
        var (a, b) = QuickPair();
        a.Send(LobbyProtocol.Leave());
        Assert.AreEqual(LobbyMessageKind.OpponentLeft, b.LastLobby!.Value.Kind);
        Assert.AreEqual(0, _store.MatchCount);
        Assert.AreEqual(0, _store.ConnectionCount);

        b.Send("M|1|4"); // もう対局はない
        Assert.AreEqual(LobbyMessageKind.OpponentLeft, b.LastLobby!.Value.Kind);
    }

    // 待っている間に切れたら、待ち行列から消える
    [Test]
    public void Disconnect_WhileWaiting_RemovesTheQueueEntry()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Quick("vanish"));
        a.Disconnect();
        Assert.IsFalse(_store.HasQueue("vanish"));
        Assert.AreEqual(0, _store.MatchCount);

        // 次に来た人は、切れた人と組まされずに待つ側になる
        var b = Client("B");
        b.Send(LobbyProtocol.Quick("vanish"));
        var bJoined = b.Lobby.Single(l => l.Kind == LobbyMessageKind.Joined);
        Assert.AreEqual(0, bJoined.Seat);
        Assert.IsFalse(bJoined.OpponentPresent);
    }

    // 対局中に切れても部屋は残り、相手に待つよう知らせる
    [Test]
    public void Disconnect_DuringAGame_KeepsTheRoomAndTellsTheOpponentToWait()
    {
        var (a, b) = QuickPair();
        b.Disconnect();
        var away = a.LastLobby!.Value;
        Assert.AreEqual(LobbyMessageKind.OpponentAway, away.Kind);
        Assert.AreEqual(90, away.Seconds);
        Assert.AreEqual(1, _store.MatchCount, "部屋は消さずに待つ");
        Assert.IsNotNull(_store.PeekMatch()!.AwaySince[1]);
    }

    // 新しく探し始めたら、今の部屋から抜ける
    [Test]
    public void StartingANewSearch_LeavesTheCurrentRoom()
    {
        var a = Client("A");
        a.Send(LobbyProtocol.Create("vanish"));
        var code = a.Lobby.Single(l => l.Kind == LobbyMessageKind.Joined).Code;
        a.Send(LobbyProtocol.Quick("vanish"));
        Assert.IsFalse(_store.HasCode("vanish", code), "前の部屋のコードは返す");
        Assert.AreEqual(1, _store.MatchCount);
    }

    // ---------- ルール ----------

    // 同じ種なら同じ始まりになる
    [Test]
    public void SameSeed_GivesTheSameStart()
    {
        var engine = new VanishEngine();
        for (int seed = 0; seed < 20; seed++)
            Assert.AreEqual(engine.Start(seed).SnapshotFor(0), engine.Start(seed).SnapshotFor(0));
    }
}
