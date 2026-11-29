using System;
using BoardGames.Core;
using BoardGames.GhostPush.Online;
using NUnit.Framework;

namespace BoardGames.GhostPush.Tests
{
    // ゴースト・プッシュの CPU と通信のテスト
    public class PushCpuAndOnlineTests
    {
        // ルール
        static readonly PushRules Rules = new PushRules();

        // (x, y) からマス番号を作る近道
        static int I(int x, int y) => PushBoard.Index(x, y);

        // 文字の行から盤を作る
        static PushState Board(string[] rows, int current, int lost0 = 0, int lost1 = 0)
        {
            var cells = new Cell[PushBoard.CellCount];
            int hole = -1;
            for (int y = 0; y < 5; y++)
            for (int x = 0; x < 5; x++)
            {
                char c = rows[y][x];
                cells[I(x, y)] = c == 'o' ? Cell.Ghost0 : c == 'O' ? Cell.Boss0 : c == 'x' ? Cell.Ghost1 : c == 'X' ? Cell.Boss1 : Cell.Empty;
                if (c == '#') hole = I(x, y);
            }
            return new PushState(cells, hole, new[] { lost0, lost1 }, 0, current, 10, GameResult.Ongoing, EndReason.None, null,
                Cell.Empty, "");
        }

        // ---------- CPU ----------

        // 勝てる押し出しがあれば指す
        [Test]
        public void Cpu_TakesAWinningPush()
        {
            // P1 の番。x を右へ動かすと P0 の親分が盤の外へ落ちる
            var s = Board(new[] { "X....", ".....", "..#..", ".....", "...xO" }, current: 1);
            for (int seed = 0; seed < 10; seed++)
            {
                var m = new PushCpu(new Random(seed)).ChooseMove(s);
                Assert.AreEqual(PushMove.Ghost(I(3, 4), Dir.Right), m);
            }
        }

        // すぐ押し出されそうな親分を守る
        [Test]
        public void Cpu_DefendsItsBossFromAnImmediatePush()
        {
            // P1 の番。何もしないと、P0 の o が右へ押して P1 の親分(右端)を落とす
            var s = Board(new[] { "...oX", ".....", "..#..", ".....", "O...." }, current: 1);
            for (int seed = 0; seed < 10; seed++)
            {
                var m = new PushCpu(new Random(seed)).ChooseMove(s);
                var t = Rules.ApplyMove(s, m);
                bool lostNext = false;
                foreach (var reply in Rules.GetLegalMoves(t))
                {
                    var u = Rules.ApplyMove(t, reply);
                    if (u.Result.IsOver && u.Result.Winner == 0) lostNext = true;
                }
                Assert.IsFalse(lostNext, $"seed {seed}: {m} では次に負ける");
            }
        }

        // いつも合法な手を返す
        [Test]
        public void Cpu_AlwaysReturnsALegalMove()
        {
            var rng = new Random(3);
            for (int g = 0; g < 6; g++)
            {
                var s = PushSetup.CreateRandom(rng);
                var cpus = new[] { new PushCpu(new Random(rng.Next()), 2), new PushCpu(new Random(rng.Next()), 2) };
                while (!s.Result.IsOver)
                {
                    var m = cpus[s.CurrentPlayer].ChooseMove(s);
                    Assert.IsTrue(Rules.IsLegal(s, m));
                    s = Rules.ApplyMove(s, m);
                }
            }
        }

        // でたらめに指す相手には、ほとんど勝つ
        [Test]
        public void Cpu_BeatsRandomMovesMostOfTheTime()
        {
            var rng = new Random(11);
            int wins = 0;
            const int games = 20;
            for (int g = 0; g < games; g++)
            {
                var s = PushSetup.Create(g % 2);
                var cpu = new PushCpu(new Random(rng.Next()), 2);
                while (!s.Result.IsOver)
                {
                    var moves = Rules.GetLegalMoves(s);
                    var m = s.CurrentPlayer == 0 ? cpu.ChooseMove(s) : moves[rng.Next(moves.Count)];
                    s = Rules.ApplyMove(s, m);
                }
                if (s.Result.Status == GameStatus.Win && s.Result.Winner == 0) wins++;
            }
            Assert.GreaterOrEqual(wins, 17, $"CPU の勝ち {wins}/{games}");
        }

        // ---------- 通信の形式 ----------

        // 局面を文字にして戻すと、すべて同じになる
        [Test]
        public void Snapshot_RoundTripsTheWholeState()
        {
            var s = PushSetup.Create(1);
            s = Rules.ApplyMove(s, PushMove.Hole(I(2, 2), Dir.Up));
            s = Rules.ApplyMove(s, PushMove.Ghost(I(0, 4), Dir.Up));
            var text = PushNetProtocol.EncodeSnapshot(MatchSnapshot.For(s, 0));
            Assert.IsTrue(PushNetProtocol.TryDecodeSnapshot(text, out var back));
            Assert.AreEqual(0, back.Viewer);
            Assert.AreEqual(s.Key, back.State.Key);
            Assert.AreEqual(s.BackKey, back.State.BackKey);
            Assert.AreEqual(s.CurrentPlayer, back.CurrentPlayer);
            Assert.AreEqual(s.Ply, back.Ply);
            Assert.AreEqual(s.LastMove, back.LastMove);
            CollectionAssert.AreEqual(s.GetLegalMoves(s.CurrentPlayer), back.State.GetLegalMoves(back.CurrentPlayer));
            Assert.AreEqual(text, PushNetProtocol.EncodeSnapshot(back));
        }

        // 終わった局面も結果ごと戻る
        [Test]
        public void Snapshot_FinishedGameKeepsTheResult()
        {
            var s = Board(new[] { "...oX", ".....", "..#..", ".....", "O...." }, current: 0);
            s = Rules.ApplyMove(s, PushMove.Ghost(I(3, 0), Dir.Right));
            Assert.IsTrue(PushNetProtocol.TryDecodeSnapshot(PushNetProtocol.EncodeSnapshot(MatchSnapshot.For(s, 1)), out var back));
            Assert.AreEqual(GameResult.WinFor(0), back.Result);
            Assert.AreEqual(EndReason.BossFell, back.EndReason);
            Assert.AreEqual(Cell.Boss1, back.State.LastFallen);
        }

        // 手を文字にして戻すと同じになり、壊れた文字は受け付けない
        [Test]
        public void Move_RoundTripsAndRejectsGarbage()
        {
            var m = PushMove.Ghost(I(3, 4), Dir.Left);
            Assert.IsTrue(PushNetProtocol.TryDecodeMove(PushNetProtocol.EncodeMove(m), out var back));
            Assert.AreEqual(m, back);
            Assert.IsFalse(PushNetProtocol.TryDecodeMove("M|1|0,25,0", out _));
            Assert.IsFalse(PushNetProtocol.TryDecodeMove("M|1|2,3,0", out _));
            Assert.IsFalse(PushNetProtocol.TryDecodeMove("M|1|0,3,4", out _));
            Assert.IsFalse(PushNetProtocol.TryDecodeMove("M|2|0,3,1", out _));
            Assert.IsFalse(PushNetProtocol.TryDecodeSnapshot("S|1|0|0", out _));
            Assert.IsFalse(PushNetProtocol.TryDecodeSnapshot(null, out _));
            Assert.AreEqual(NetMessageKind.Rematch, PushNetProtocol.KindOf(PushNetProtocol.EncodeRematch()));
        }

        // 墓穴の上におばけがいる局面は受け付けない
        [Test]
        public void Snapshot_RejectsAGhostOnTheHole()
        {
            var text = PushNetProtocol.EncodeSnapshot(MatchSnapshot.For(PushSetup.Create(0), 0));
            var bad = text.Replace("|12|", "|0|"); // 墓穴をおばけのいるマスにする
            Assert.IsFalse(PushNetProtocol.TryDecodeSnapshot(bad, out _));
        }

        // ---------- オンライン(ホストとゲスト) ----------

        // ホストとゲストで最後まで指し、再戦もできる
        [Test]
        public void Online_HostAndGuestPlayToTheEndAndRematch()
        {
            LoopbackTransport.CreatePair(out var a, out var b);
            var host = new OnlineMatch(a, isHost: true, rng: new Random(5));
            var guest = new OnlineMatch(b, isHost: false);
            host.StartNewGame();
            a.Pump();
            Assert.IsNotNull(guest.Snapshot);
            Assert.AreEqual(1, guest.LocalPlayer);

            var rng = new Random(9);
            int guard = 0;
            while (!host.Snapshot.Result.IsOver && guard++ < 500)
            {
                var side = host.Snapshot.CurrentPlayer == 0 ? (IPushMatch)host : guest;
                var moves = side.Snapshot.State.GetLegalMoves(side.LocalPlayer);
                side.SubmitLocalMove(moves[rng.Next(moves.Count)]);
                a.Pump();
                Assert.AreEqual(host.Snapshot.State.Key, guest.Snapshot.State.Key);
            }
            Assert.IsTrue(guest.Snapshot.Result.IsOver);

            int plyBefore = host.Snapshot.Ply;
            host.RequestRematch();
            a.Pump();
            Assert.IsTrue(guest.OpponentWantsRematch);
            guest.RequestRematch();
            a.Pump();
            Assert.AreEqual(0, host.Snapshot.Ply);
            Assert.AreEqual(0, guest.Snapshot.Ply);
            Assert.IsFalse(guest.LocalWantsRematch);
            Assert.Greater(plyBefore, 0);
        }

        // ゲストは手番でないときに指せない
        [Test]
        public void Online_GuestCannotMoveOutOfTurn()
        {
            LoopbackTransport.CreatePair(out var a, out var b);
            var host = new OnlineMatch(a, isHost: true, rng: new Random(1));
            var guest = new OnlineMatch(b, isHost: false);
            host.StartNewGame();
            a.Pump();
            if (host.Snapshot.CurrentPlayer == 1)
            {
                var m = guest.Snapshot.State.GetLegalMoves(1)[0];
                guest.SubmitLocalMove(m);
                a.Pump();
            }
            int ply = host.Snapshot.Ply;
            // 相手の番に、ゲストが手を送っても何も起きない
            b.Send(PushNetProtocol.EncodeMove(PushMove.Ghost(I(0, 0), Dir.Down)));
            a.Pump();
            Assert.AreEqual(ply, host.Snapshot.Ply);
        }

        // サーバー対戦のゲストは、渡された席を使う
        [Test]
        public void Online_ServerSeatConstructorUsesTheGivenSeat()
        {
            LoopbackTransport.CreatePair(out var a, out _);
            var m = new OnlineMatch(a, 0);
            Assert.AreEqual(0, m.LocalPlayer);
            Assert.IsFalse(m.IsHost);
            Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineMatch(a, 2));
        }
    }
}
