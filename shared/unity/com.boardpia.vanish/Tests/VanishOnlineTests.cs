using System;
using System.Linq;
using BoardGames.Core;
using BoardGames.Vanish.Online;
using NUnit.Framework;

namespace BoardGames.Vanish.Tests
{
    // ゴースト・バニッシュの通信とオンライン対局のテスト
    public class VanishOnlineTests
    {
        LoopbackTransport _hostLink;
        LoopbackTransport _guestLink;
        OnlineMatch _host;
        OnlineMatch _guest;
        readonly VanishRules _rules = new VanishRules();

        [SetUp]
        // ホストとゲストをつないだ 2 つの対局を用意する
        public void SetUp()
        {
            LoopbackTransport.CreatePair(out _hostLink, out _guestLink);
            _host = new OnlineMatch(_hostLink, true, new Random(1));
            _guest = new OnlineMatch(_guestLink, false);
        }

        // たまったメッセージを届ける
        void Pump() => _hostLink.Pump();

        // ---------- プロトコル ----------

        // 最初の局面を文字にして戻すと同じになる
        [Test]
        public void Snapshot_RoundTripsInitialState()
        {
            var state = VanishState.Initial(1);
            Assert.IsTrue(VanishNetProtocol.TryDecodeSnapshot(VanishNetProtocol.EncodeSnapshot(state), out var decoded));
            AssertSameState(state, decoded);
        }

        // 駒が消えたあとの局面も同じに戻る
        [Test]
        public void Snapshot_RoundTripsAfterVanish()
        {
            var state = VanishState.Initial(0);
            foreach (int c in new[] { 0, 1, 5, 2, 7, 3, 6 }) state = _rules.ApplyMove(state, VanishMove.Place(c));
            Assert.AreEqual(0, state.LastVanished);

            Assert.IsTrue(VanishNetProtocol.TryDecodeSnapshot(VanishNetProtocol.EncodeSnapshot(state), out var decoded));
            AssertSameState(state, decoded);
        }

        // 列がそろって終わった局面も同じに戻る
        [Test]
        public void Snapshot_RoundTripsFinishedGameWithWinningLine()
        {
            var state = VanishState.Initial(0);
            foreach (int c in new[] { 0, 3, 1, 4, 2 }) state = _rules.ApplyMove(state, VanishMove.Place(c));
            Assert.IsTrue(state.Result.IsOver);

            Assert.IsTrue(VanishNetProtocol.TryDecodeSnapshot(VanishNetProtocol.EncodeSnapshot(state), out var decoded));
            AssertSameState(state, decoded);
            CollectionAssert.AreEqual(state.WinningLine.ToArray(), decoded.WinningLine.ToArray());
        }

        // 手を文字にして戻すと同じになる
        [Test]
        public void Move_RoundTrips()
        {
            for (int c = 0; c < VanishState.CellCount; c++)
            {
                var m = VanishMove.Place(c);
                Assert.IsTrue(VanishNetProtocol.TryDecodeMove(VanishNetProtocol.EncodeMove(m), out var decoded));
                Assert.AreEqual(m, decoded);
            }
        }

        // 形のおかしいメッセージは受け付けない
        [Test]
        public void MalformedMessages_AreRejected()
        {
            foreach (var bad in new[]
                     {
                         "", "S", "S|9|x", "M|1|", "M|1|a", "M|1|-1", "M|1|9", "M|1|1,2", "X|1",
                         "S|1|0|0|0|-1|0|-|-1|-|-", // 項目が足りない
                         "S|1|0|0|0|-1|0|-|-1|-|0,1,2,3|-", // 4 体
                         "S|1|0|0|0|-1|0|-|-1|-|0,1|1", // マスの重複
                         "S|1|0|0|0|-1|0|-|-1|-|0,9|-", // 範囲外
                         "S|1|0|0|0|-1|0|-|-1|0,1,5|-|-", // 存在しない列
                         "S|1|2|0|0|-1|0|-|-1|-|-|-", // 手番が不正
                         "S|1|0|0|0|-1|0|-|12|-|-|-", // 消えたマスが範囲外
                     })
            {
                Assert.IsFalse(VanishNetProtocol.TryDecodeSnapshot(bad, out _), bad);
                Assert.IsFalse(VanishNetProtocol.TryDecodeMove(bad, out _), bad);
            }
        }

        // ---------- 対局の進行 ----------

        // 始めると、両者が同じ局面を持つ
        [Test]
        public void StartNewGame_GivesBothSidesTheSameState()
        {
            _host.StartNewGame();
            Pump();
            Assert.IsNotNull(_guest.State);
            Assert.AreEqual(0, _guest.State.Ply);
            Assert.AreEqual(_host.State.CurrentPlayer, _guest.State.CurrentPlayer);
            Assert.AreEqual(0, _host.LocalPlayer);
            Assert.AreEqual(1, _guest.LocalPlayer);
        }

        // 先手は対局ごとにランダム
        [Test]
        public void FirstPlayer_IsRandomAcrossGames()
        {
            var seen = new bool[2];
            for (int i = 0; i < 20; i++)
            {
                _host.StartNewGame();
                seen[_host.State.CurrentPlayer] = true;
            }
            Assert.IsTrue(seen[0] && seen[1]);
        }

        // 最後まで指しても、両者の局面がいつも同じ
        [Test]
        public void FullGame_BothSidesAgreeOnEveryState()
        {
            _host.StartNewGame();
            Pump();
            var rng = new Random(8);
            int guard = 0;
            while (!_host.State.Result.IsOver && guard++ < 200)
            {
                var side = _host.State.CurrentPlayer == 0 ? _host : _guest;
                var moves = _rules.GetLegalMoves(side.State);
                Assert.IsTrue(side.SubmitMove(moves[rng.Next(moves.Count)]));
                Pump();
                AssertSameState(_host.State, _guest.State);
            }
            Assert.IsTrue(_guest.State.Result.IsOver);
        }

        // 手番でないときの手は、送る前に断る
        [Test]
        public void MoveOutOfTurn_IsRefusedLocally()
        {
            _host.StartNewGame();
            Pump();
            var waiting = _host.State.CurrentPlayer == 0 ? _guest : _host;
            Assert.IsFalse(waiting.SubmitMove(VanishMove.Place(0)));
            Pump();
            Assert.AreEqual(0, _host.State.Ply);
            Assert.AreEqual(0, _guest.State.Ply);
        }

        // 改造されたゲストの不正な手を、ホストが断って局面を送り直す
        [Test]
        public void Host_RejectsIllegalMoveFromTamperedGuestAndResyncs()
        {
            _host.StartNewGame();
            Pump();
            // ゲストの手番で、マス 4 が埋まっている局面にする
            if (_host.State.CurrentPlayer == 1)
            {
                _guest.SubmitMove(VanishMove.Place(0));
                Pump();
            }
            _host.SubmitMove(VanishMove.Place(4));
            Pump();
            Assert.AreEqual(1, _host.State.CurrentPlayer);

            int ply = _host.State.Ply;
            string error = null;
            _host.ProtocolError += e => error = e;
            int guestUpdates = 0;
            _guest.StateChanged += _ => guestUpdates++;

            // 改造クライアントを想定: 埋まっているマスに置く
            _guestLink.Send(VanishNetProtocol.EncodeMove(VanishMove.Place(4)));
            Pump();

            Assert.AreEqual(ply, _host.State.Ply);
            Assert.IsNotNull(error);
            Assert.AreEqual(1, guestUpdates, "host should resend the current state after a rejected move");
            Assert.AreEqual(ply, _guest.State.Ply);
        }

        // ホストはゲストから届いた局面を無視する
        [Test]
        public void Host_IgnoresSnapshotFromGuest()
        {
            _host.StartNewGame();
            Pump();
            string error = null;
            _host.ProtocolError += e => error = e;
            _guestLink.Send(VanishNetProtocol.EncodeSnapshot(VanishState.Initial(1)));
            Pump();
            Assert.IsNotNull(error);
            Assert.AreEqual(0, _host.State.Ply);
        }

        // 再戦は両者が希望したときだけ始まる
        [Test]
        public void Rematch_StartsOnlyWhenBothRequest()
        {
            _host.StartNewGame();
            Pump();
            PlayRandomGame(new Random(3));

            _guest.RequestRematch();
            Pump();
            Assert.IsTrue(_host.OpponentWantsRematch);
            Assert.IsTrue(_host.State.Result.IsOver, "must not restart with only one request");

            _host.RequestRematch();
            Pump();
            Assert.IsFalse(_host.State.Result.IsOver);
            Assert.AreEqual(0, _guest.State.Ply);
            Assert.IsFalse(_guest.LocalWantsRematch);
            Assert.IsFalse(_host.OpponentWantsRematch);
        }

        // 対局中の再戦の希望は無視する
        [Test]
        public void RematchRequest_DuringGame_IsIgnored()
        {
            _host.StartNewGame();
            Pump();
            _guest.RequestRematch();
            Pump();
            Assert.IsFalse(_host.OpponentWantsRematch);
            Assert.IsFalse(_guest.LocalWantsRematch);
        }

        // ---------- サーバー対戦のゲスト(席をサーバーが決める) ----------

        // サーバー対戦のゲストは、サーバーが決めた席を使う
        [Test]
        public void ServerGuest_UsesTheSeatGivenByTheServer()
        {
            LoopbackTransport.CreatePair(out var server, out var client);
            var seat0 = new OnlineMatch(client, 0);
            Assert.IsFalse(seat0.IsHost);
            Assert.AreEqual(0, seat0.LocalPlayer);
            Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineMatch(client, 2));
        }

        // 席 0 のサーバー対戦のゲストは、自分の手番のときだけ手を送る
        [Test]
        public void ServerGuest_OnSeat0_SendsMovesOnlyOnItsTurn()
        {
            LoopbackTransport.CreatePair(out var server, out var client);
            var seat0 = new OnlineMatch(client, 0);
            server.Send(VanishNetProtocol.EncodeSnapshot(VanishState.Initial(0)));
            server.Pump();
            Assert.AreEqual(0, seat0.State.CurrentPlayer);

            var move = _rules.GetLegalMoves(seat0.State)[0];
            Assert.IsTrue(seat0.SubmitMove(move));
            Assert.AreEqual(VanishNetProtocol.EncodeMove(move), client.SentLog.Last(), "手はサーバーに送るだけ");
            Assert.AreEqual(0, seat0.State.Ply, "局面はサーバーから届くまで変えない");

            server.Send(VanishNetProtocol.EncodeSnapshot(_rules.ApplyMove(VanishState.Initial(0), move)));
            server.Pump();
            Assert.AreEqual(1, seat0.State.CurrentPlayer);
            Assert.IsFalse(seat0.SubmitMove(_rules.GetLegalMoves(seat0.State)[0]), "相手の番には打てない");
        }

        // ---------- 補助 ----------

        // 両者がでたらめに指して最後まで進める
        void PlayRandomGame(Random rng)
        {
            int guard = 0;
            while (!_host.State.Result.IsOver && guard++ < 200)
            {
                var side = _host.State.CurrentPlayer == 0 ? _host : _guest;
                var moves = _rules.GetLegalMoves(side.State);
                side.SubmitMove(moves[rng.Next(moves.Count)]);
                Pump();
            }
            Assert.IsTrue(_host.State.Result.IsOver);
        }

        // 2 つの局面が同じか確かめる
        static void AssertSameState(VanishState expected, VanishState actual)
        {
            Assert.AreEqual(expected.CurrentPlayer, actual.CurrentPlayer);
            Assert.AreEqual(expected.Ply, actual.Ply);
            Assert.AreEqual(expected.Result.Status, actual.Result.Status);
            Assert.AreEqual(expected.Result.Winner, actual.Result.Winner);
            Assert.AreEqual(expected.EndReason, actual.EndReason);
            Assert.AreEqual(expected.LastMove, actual.LastMove);
            Assert.AreEqual(expected.LastVanished, actual.LastVanished);
            Assert.AreEqual(expected.WinningLine == null, actual.WinningLine == null);
            for (int p = 0; p < 2; p++)
                CollectionAssert.AreEqual(expected.PiecesOf(p).ToArray(), actual.PiecesOf(p).ToArray(), $"player {p}");
            for (int c = 0; c < VanishState.CellCount; c++) Assert.AreEqual(expected.At(c), actual.At(c), $"cell {c}");
        }
    }
}
