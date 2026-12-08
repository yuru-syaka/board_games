using System;
using System.Collections.Generic;
using System.Linq;
using BoardGames.Core;
using BoardGames.GhostLantern.Online;
using NUnit.Framework;

namespace BoardGames.GhostLantern.Tests
{
    // ゴースト・ランタンのルール・CPU・通信のテスト
    public class LanternTests
    {
        readonly LanternRules _rules = new LanternRules();

        const int L = (int)Tile.Lamp, P = (int)Tile.Pumpkin, G = (int)Tile.Ghost;

        // CPU だけで最後まで指す（1 手ごとに onEach を呼ぶ）
        LanternState PlayOut(int players, int seed, Action<LanternState> onEach = null, int level = 2)
        {
            var s = LanternSetup.Create(players, seed);
            var cpus = Enumerable.Range(0, players).Select(i => new LanternCpu(new Random(seed * 17 + i), level)).ToArray();
            int guard = 0;
            while (!s.Result.IsOver)
            {
                onEach?.Invoke(s);
                Assert.Less(++guard, 3000, "対局が終わらない");
                var move = cpus[s.CurrentPlayer].ChooseMove(LanternPlayerView.Create(s, s.CurrentPlayer));
                Assert.IsTrue(_rules.IsLegal(s, move), move.ToString());
                s = _rules.ApplyMove(s, move);
            }
            onEach?.Invoke(s);
            return s;
        }

        // 全員が最初の 1 枚を伏せ終えた局面（tiles[i] を i の人が伏せる）
        LanternState AfterSetup(int seed, params int[] tiles)
        {
            var s = LanternSetup.Create(tiles.Length, seed);
            while (s.Phase == LanternPhase.Setup) s = _rules.ApplyMove(s, LanternMove.Place(tiles[s.CurrentPlayer]));
            return s;
        }

        // 手番の人以外が全員おりる
        LanternState AllOthersPass(LanternState s)
        {
            while (s.Phase == LanternPhase.Bid) s = _rules.ApplyMove(s, LanternMove.Pass);
            return s;
        }

        // ---------- 準備 ----------

        // 全員に 5 枚（ちょうちん 3・かぼちゃ 1・おばけ 1）を配り、最初の 1 枚を伏せる段階から始まる
        [Test]
        public void Setup_DealsFiveTilesAndStartsWithPlacing([Values(3, 4, 5)] int players)
        {
            var s = LanternSetup.Create(players, 9);
            Assert.AreEqual(LanternPhase.Setup, s.Phase);
            Assert.AreEqual(s.StartPlayer, s.CurrentPlayer);
            foreach (var p in s.Players)
            {
                Assert.AreEqual(5, p.Hand.Count);
                Assert.AreEqual(3, p.Hand.Count(t => t == L));
                Assert.AreEqual(1, p.Hand.Count(t => t == P));
                Assert.AreEqual(1, p.Hand.Count(t => t == G));
            }
        }

        // 2 人や 6 人では始められない
        [Test]
        public void Setup_RejectsWrongPlayerCounts()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LanternSetup.Create(2, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LanternSetup.Create(6, 1));
        }

        // 最初に始める人は種で変わる
        [Test]
        public void Setup_StartPlayerDependsOnSeed()
        {
            var starts = Enumerable.Range(0, 60).Select(seed => LanternSetup.Create(4, seed).StartPlayer).Distinct().Count();
            Assert.AreEqual(4, starts);
        }

        // 最初の 1 枚を全員が伏せると、始める人から積む・宣言する段階になる。最初の 1 枚では宣言できない
        [Test]
        public void SetupPhase_AllPlaceThenStartPlayerActs()
        {
            var s = LanternSetup.Create(3, 4);
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Bid(1)));
            int start = s.StartPlayer;
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual((start + i) % 3, s.CurrentPlayer);
                s = _rules.ApplyMove(s, LanternMove.Place(L));
            }
            Assert.AreEqual(LanternPhase.Stack, s.Phase);
            Assert.AreEqual(start, s.CurrentPlayer);
            Assert.AreEqual(3, s.TilesOnTable);
            Assert.IsTrue(s.Players.All(p => p.Stack.Count == 1 && p.Hand.Count == 4));
        }

        // ---------- 積む・宣言 ----------

        // 積むと次の人へ。宣言は 1 〜 場の枚数
        [Test]
        public void StackPhase_PlaceMovesOnAndBidIsLimitedByTilesOnTable()
        {
            var s = AfterSetup(1, L, L, L);
            int first = s.CurrentPlayer;
            s = _rules.ApplyMove(s, LanternMove.Place(P));
            Assert.AreEqual((first + 1) % 3, s.CurrentPlayer);
            Assert.AreEqual(4, s.TilesOnTable);
            Assert.IsTrue(_rules.IsLegal(s, LanternMove.Bid(4)));
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Bid(5)));
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Bid(0)));
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Pass));
        }

        // 持っていない種類のタイルは伏せられない
        [Test]
        public void Place_RequiresTileInHand()
        {
            var s = AfterSetup(1, G, L, L);
            if (s.CurrentPlayer == 0) Assert.IsFalse(_rules.IsLegal(s, LanternMove.Place(G)));
            var p = s.Players[s.CurrentPlayer];
            p.Hand.RemoveAll(t => t == P);
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Place(P)));
        }

        // 手元が空なら宣言しかできない
        [Test]
        public void StackPhase_EmptyHandMustBid()
        {
            var s = AfterSetup(1, L, L, L);
            s.Players[s.CurrentPlayer].Hand.Clear();
            var moves = _rules.GetLegalMoves(s);
            Assert.IsTrue(moves.All(m => m.Kind == MoveKind.Bid));
            Assert.AreEqual(3, moves.Count);
        }

        // せり上げは今の宣言より大きい数か、おりる。おりた人は飛ばされ、最後の 1 人が挑戦者になる
        [Test]
        public void Bidding_RaisePassAndLastOneChallenges()
        {
            var s = AfterSetup(2, L, L, L);
            for (int i = 0; i < 3; i++) s = _rules.ApplyMove(s, LanternMove.Place(L)); // 6 枚
            int a = s.CurrentPlayer, b = (a + 1) % 3, c = (a + 2) % 3;
            s = _rules.ApplyMove(s, LanternMove.Bid(2));
            Assert.AreEqual(LanternPhase.Bid, s.Phase);
            Assert.AreEqual(b, s.CurrentPlayer);
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Bid(2)));
            s = _rules.ApplyMove(s, LanternMove.Pass);
            Assert.AreEqual(c, s.CurrentPlayer);
            s = _rules.ApplyMove(s, LanternMove.Bid(3));
            Assert.AreEqual(a, s.CurrentPlayer, "おりた b は飛ばす");
            s = _rules.ApplyMove(s, LanternMove.Pass);
            Assert.AreEqual(LanternPhase.Reveal, s.Phase);
            Assert.AreEqual(c, s.HighBidder);
            Assert.AreEqual(c, s.CurrentPlayer);
        }

        // 場の枚数まで宣言したら、すぐ挑戦になる
        [Test]
        public void Bidding_MaxBidStartsChallengeImmediately()
        {
            var s = AfterSetup(3, L, L, L);
            int a = s.CurrentPlayer;
            s = _rules.ApplyMove(s, LanternMove.Bid(3));
            Assert.AreEqual(LanternPhase.Reveal, s.Phase, "ほかの人はせり上げられない");
            Assert.AreEqual(1, s.Lights, "自分の 1 枚はもうめくった");
            s = _rules.ApplyMove(s, LanternMove.Flip((a + 1) % 3));
            s = _rules.ApplyMove(s, LanternMove.Flip((a + 2) % 3));
            Assert.AreEqual(LanternLogic.SuccessStars, s.Players[a].Stars, "全部ちょうちんなので成功");
        }

        // ---------- めくる ----------

        // 挑戦者の山は自動でめくられ、かぼちゃはあかり 2 つ
        [Test]
        public void Challenge_OwnStackIsFlippedAndPumpkinCountsTwo()
        {
            var s = AfterSetup(5, P, P, P);
            int a = s.CurrentPlayer;
            s = _rules.ApplyMove(s, LanternMove.Bid(2));
            s = AllOthersPass(s);
            // 自分のかぼちゃ 1 枚だけで 2 つ灯るので成功
            Assert.AreEqual(2, s.Players[a].Stars);
            Assert.AreEqual(LanternPhase.Setup, s.Phase);
            Assert.AreEqual(a, s.StartPlayer, "成功した人から次のラウンド");
            Assert.AreEqual(2, s.Round);
            Assert.IsTrue(s.Players.All(p => p.Stack.Count == 0 && p.Hand.Count == 5), "タイルは手元に戻る");
        }

        // 自分の山を全部めくったあとは、ほかの人の山のいちばん上を選んでめくる
        [Test]
        public void Reveal_FlipsTopOfOtherStacks()
        {
            var s = AfterSetup(6, L, L, L);
            int a = s.CurrentPlayer, b = (a + 1) % 3;
            s = _rules.ApplyMove(s, LanternMove.Place(P)); // a の山: L, P
            s = _rules.ApplyMove(s, LanternMove.Place(G)); // b の山: L, G(上)
            s = _rules.ApplyMove(s, LanternMove.Place(L));
            s = _rules.ApplyMove(s, LanternMove.Bid(5));   // a の山で 3、あと 2
            s = AllOthersPass(s);
            Assert.AreEqual(LanternPhase.Reveal, s.Phase);
            Assert.AreEqual(3, s.Lights);
            Assert.IsFalse(_rules.IsLegal(s, LanternMove.Flip(a)), "自分の山はもうめくれない");
            var c = (a + 2) % 3;
            s = _rules.ApplyMove(s, LanternMove.Flip(c));
            Assert.AreEqual(4, s.Lights);
            Assert.AreEqual(1, s.Players[c].Revealed);
            s = _rules.ApplyMove(s, LanternMove.Flip(c));
            Assert.AreEqual(2, s.Players[a].Stars, "5 つ灯った");
        }

        // ほかの人のおばけで失敗: 持ち主に★1、挑戦者はタイルを 1 枚失う。次は持ち主から
        [Test]
        public void Fail_OthersGhostScoresScareAndChallengerLosesATile()
        {
            var s = AfterSetup(7, L, L, L);
            int a = s.CurrentPlayer, b = (a + 1) % 3;
            s = _rules.ApplyMove(s, LanternMove.Place(L));
            s = _rules.ApplyMove(s, LanternMove.Place(G)); // b の山の上がおばけ
            s = _rules.ApplyMove(s, LanternMove.Place(L));
            s = _rules.ApplyMove(s, LanternMove.Bid(4));
            s = AllOthersPass(s);
            s = _rules.ApplyMove(s, LanternMove.Flip(b));
            Assert.AreEqual(0, s.Players[a].Stars);
            Assert.AreEqual(1, s.Players[b].Stars);
            Assert.AreEqual(4, s.Players[a].TileCount);
            Assert.AreEqual(5, s.Players[b].TileCount);
            Assert.AreEqual(b, s.StartPlayer);
            Assert.AreEqual(LanternPhase.Setup, s.Phase);
        }

        // 自分のおばけで失敗: ★は動かず、捨てるタイルを自分で選ぶ
        [Test]
        public void Fail_OwnGhostLetsChallengerChooseDiscard()
        {
            var s = AfterSetup(8, L, L, L);
            int a = s.CurrentPlayer;
            s.Players[a].Stack[0] = G; // 自分の山におばけ
            s.Players[a].Hand.Remove(G);
            s.Players[a].Hand.Add(L);
            s = _rules.ApplyMove(s, LanternMove.Bid(1));
            s = AllOthersPass(s);
            Assert.AreEqual(LanternPhase.Discard, s.Phase);
            Assert.AreEqual(a, s.CurrentPlayer);
            Assert.IsTrue(s.Players.All(p => p.Stars == 0));
            s = _rules.ApplyMove(s, LanternMove.Discard(P));
            Assert.AreEqual(4, s.Players[a].TileCount);
            Assert.IsFalse(s.Players[a].Hand.Contains(P));
            Assert.AreEqual(a, s.StartPlayer);
        }

        // ★5 つで勝ち（成功でも、おどかしでも）
        [Test]
        public void Stars_FiveWins()
        {
            var s = AfterSetup(9, L, L, L);
            int a = s.CurrentPlayer;
            s.Players[a].Stars = 3;
            s = _rules.ApplyMove(s, LanternMove.Bid(1));
            s = AllOthersPass(s);
            Assert.AreEqual(GameResult.WinFor(a), s.Result);
            Assert.AreEqual(LanternPhase.Over, s.Phase);

            var t = AfterSetup(10, L, L, L);
            int c = t.CurrentPlayer, d = (c + 1) % 3;
            t.Players[d].Stars = 4;
            t.Players[d].Stack[0] = G;
            t.Players[d].Hand.Remove(G);
            t.Players[d].Hand.Add(L);
            t = _rules.ApplyMove(t, LanternMove.Bid(2));
            t = AllOthersPass(t);
            t = _rules.ApplyMove(t, LanternMove.Flip(d));
            Assert.AreEqual(GameResult.WinFor(d), t.Result, "おどかしで 5 つ");
        }

        // タイルがなくなったら脱落。残り 1 人ならその人の勝ち
        [Test]
        public void Elimination_LastPlayerStandingWins()
        {
            var s = AfterSetup(11, L, L, L);
            int a = s.CurrentPlayer, b = (a + 1) % 3, c = (a + 2) % 3;
            // c はもう脱落していて、a は山の 1 枚だけ
            s.Players[c].OutRound = 1;
            s.Players[c].Stack.Clear();
            s.Players[c].Hand.Clear();
            s.Players[a].Hand.Clear();
            s.Players[b].Stack[0] = G;
            s.Players[b].Hand.Remove(G);
            s.Players[b].Hand.Add(L);
            s = _rules.ApplyMove(s, LanternMove.Bid(2));
            s = AllOthersPass(s);
            s = _rules.ApplyMove(s, LanternMove.Flip(b));
            Assert.AreEqual(0, s.Players[a].TileCount);
            Assert.IsFalse(s.Players[a].IsIn);
            Assert.AreEqual(GameResult.WinFor(b), s.Result);
        }

        // 脱落した人は手番が飛ばされ、山もない
        [Test]
        public void Elimination_OutPlayersAreSkipped()
        {
            var s = LanternSetup.Create(4, 12);
            int start = s.StartPlayer, gone = (start + 1) % 4;
            s.Players[gone].OutRound = 1;
            s.Players[gone].Hand.Clear();
            s.Players[gone].Decided = true;
            var seen = new List<int>();
            while (s.Phase == LanternPhase.Setup)
            {
                seen.Add(s.CurrentPlayer);
                s = _rules.ApplyMove(s, LanternMove.Place(L));
            }
            CollectionAssert.DoesNotContain(seen, gone);
            s = _rules.ApplyMove(s, LanternMove.Place(L));
            Assert.AreNotEqual(gone, s.CurrentPlayer);
        }

        // 失ったタイルは、ほかの人には分からない
        [Test]
        public void LostTile_IsHiddenFromOthers()
        {
            var s = AfterSetup(13, L, L, L);
            int a = s.CurrentPlayer, b = (a + 1) % 3;
            s.Players[b].Stack[0] = G;
            s.Players[b].Hand.Remove(G);
            s.Players[b].Hand.Add(L);
            s = _rules.ApplyMove(s, LanternMove.Bid(2));
            s = AllOthersPass(s);
            s = _rules.ApplyMove(s, LanternMove.Flip(b));
            var lost = s.Events.Last(e => e.Kind == EventKind.Lost);
            Assert.AreEqual(a, lost.Player);
            Assert.AreEqual(-1, lost.Tile);
            var view = LanternPlayerView.Create(s, b);
            Assert.IsTrue(view.Masked.Players[a].Hand.All(t => t == -1));
            Assert.AreEqual(4, view.HandCount(a));
            Assert.AreEqual(0, view.Masked.Seed, "種から失ったタイルを割り出せない");
        }

        // ---------- 見え方 ----------

        // ほかの人の手元とめくられていない山は見えず、めくられたタイルは見える
        [Test]
        public void View_HidesUnrevealedTiles()
        {
            var s = AfterSetup(14, L, L, L);
            int a = s.CurrentPlayer, b = (a + 1) % 3;
            s = _rules.ApplyMove(s, LanternMove.Place(P));
            s = _rules.ApplyMove(s, LanternMove.Place(P));
            s = _rules.ApplyMove(s, LanternMove.Place(L));
            s = _rules.ApplyMove(s, LanternMove.Bid(6));
            // a の山 3 を灯し、b の山の上(かぼちゃ)をめくる前
            var v = LanternPlayerView.Create(s, b);
            Assert.AreEqual(LanternPhase.Reveal, s.Phase);
            CollectionAssert.AreEqual(new[] { L, P }, v.Stack(a).ToArray(), "挑戦者の山はめくられた");
            CollectionAssert.AreEqual(new[] { L, P }, v.Stack(b).ToArray(), "自分の山は見える");
            var c = (a + 2) % 3;
            CollectionAssert.AreEqual(new[] { -1, -1 }, v.Stack(c).ToArray());
            Assert.IsTrue(v.Masked.Players[a].Hand.All(t => t == -1));
            Assert.AreEqual(P, v.StackTileFromTop(b, 0));
        }

        // ---------- CPU と通し ----------

        // CPU だけで最後まで遊べ、どの手も合法。★5 か、最後の 1 人か、ラウンドの上限で終わる
        [Test]
        public void CpuGames_FinishWithLegalMoves([Values(3, 4, 5)] int players, [Values(1, 2, 3)] int level)
        {
            for (int seed = 0; seed < 15; seed++)
            {
                var s = PlayOut(players, seed + players * 100 + level * 1000, null, level);
                Assert.IsTrue(s.Result.IsOver);
                Assert.AreEqual(LanternPhase.Over, s.Phase);
                if (s.Result.Status == GameStatus.Win)
                {
                    var w = s.Players[s.Result.Winner];
                    Assert.IsTrue(w.Stars >= LanternLogic.StarsToWin || s.PlayersIn == 1 || s.Round == LanternLogic.MaxRounds);
                }
            }
        }

        // 対局中ずっと、タイルの総数は減るだけで、各自 5 枚を超えない
        [Test]
        public void CpuGames_KeepTileInvariants()
        {
            PlayOut(5, 77, s =>
            {
                foreach (var p in s.Players)
                {
                    Assert.LessOrEqual(p.TileCount, 5);
                    Assert.LessOrEqual(p.Revealed, p.Stack.Count);
                    Assert.LessOrEqual(p.Hand.Count(t => t == G) + p.Stack.Count(t => t == G), 1);
                    if (!p.IsIn) Assert.AreEqual(0, p.TileCount);
                }
            });
        }

        // CPU はずるをしない: 見えていないタイルは知らない（伏せた局面から選んでも合法手になる）
        [Test]
        public void Cpu_WorksFromMaskedViewOnly()
        {
            var s = LanternSetup.Create(4, 31);
            var cpu = new LanternCpu(new Random(1));
            for (int i = 0; i < 200 && !s.Result.IsOver; i++)
            {
                var v = LanternPlayerView.Create(s, s.CurrentPlayer);
                var m = cpu.ChooseMove(v);
                Assert.IsTrue(v.IsLegal(m));
                s = _rules.ApplyMove(s, m);
            }
        }

        // 同じ種なら同じ対局になる
        [Test]
        public void Determinism_SameSeedSameGame()
        {
            var a = PlayOut(4, 5);
            var b = PlayOut(4, 5);
            Assert.AreEqual(a.Ply, b.Ply);
            Assert.AreEqual(a.Result, b.Result);
        }

        // 順位: 勝った人が 1 位、脱落した人は下
        [Test]
        public void Ranking_WinnerFirstAndOutPlayersLast()
        {
            var s = LanternSetup.Create(4, 1);
            s.Players[0].Stars = 4;
            s.Players[1].Stars = 2;
            s.Players[2].OutRound = 3;
            s.Players[2].Hand.Clear();
            s.Players[3].Stars = 2;
            s.Players[3].Hand.RemoveAt(0);
            CollectionAssert.AreEqual(new[] { 0, 1, 3, 2 }, LanternRules.Ranking(s));
            s.Result = GameResult.WinFor(1);
            Assert.AreEqual(0, LanternRules.Ranking(s)[1]);
        }

        // ---------- 通信 ----------

        // 局面を文字にして読み戻すと、同じ見え方になる（対局の途中のいろいろな局面で）
        [Test]
        public void Protocol_SnapshotRoundTrips()
        {
            int checkedCount = 0;
            PlayOut(4, 21, s =>
            {
                for (int viewer = 0; viewer < s.PlayerCount; viewer++)
                {
                    var snap = MatchSnapshot.For(s, viewer);
                    var text = LanternNetProtocol.EncodeSnapshot(snap);
                    Assert.IsTrue(LanternNetProtocol.TryDecodeSnapshot(text, out var back), text);
                    Assert.AreEqual(text, LanternNetProtocol.EncodeSnapshot(back));
                    CollectionAssert.AreEqual(snap.View.GetLegalMoves().ToArray(), back.View.GetLegalMoves().ToArray());
                    checkedCount++;
                }
            });
            Assert.Greater(checkedCount, 40);
        }

        // 伏せてあるはずのタイルが入った局面や、壊れた文字は読まない
        [Test]
        public void Protocol_RejectsLeakedOrBrokenSnapshots()
        {
            var s = AfterSetup(3, L, L, L);
            var text = LanternNetProtocol.EncodeSnapshot(MatchSnapshot.For(s, 0));
            Assert.IsTrue(LanternNetProtocol.TryDecodeSnapshot(text, out _));
            // 席 1 の手元の中身が見えている（漏れている）
            var parts = text.Split('|');
            var players = parts[14].Split(';');
            var f = players[1].Split(':');
            f[1] = string.Join("/", s.Players[1].Hand);
            players[1] = string.Join(":", f);
            parts[14] = string.Join(";", players);
            Assert.IsFalse(LanternNetProtocol.TryDecodeSnapshot(string.Join("|", parts), out _));
            Assert.IsFalse(LanternNetProtocol.TryDecodeSnapshot("S|1|0|3", out _));
            Assert.IsFalse(LanternNetProtocol.TryDecodeSnapshot(text.Replace("S|1|", "S|2|"), out _));
            Assert.IsFalse(LanternNetProtocol.TryDecodeSnapshot("", out _));
        }

        // 手と再戦の文字
        [Test]
        public void Protocol_MovesRoundTrip()
        {
            foreach (var m in new[] { LanternMove.Place(P), LanternMove.Bid(7), LanternMove.Pass, LanternMove.Flip(2), LanternMove.Discard(G) })
            {
                Assert.IsTrue(LanternNetProtocol.TryDecodeMove(LanternNetProtocol.EncodeMove(m), out var back));
                Assert.AreEqual(m, back);
            }
            Assert.IsFalse(LanternNetProtocol.TryDecodeMove("M|1|9|0", out _));
            Assert.IsFalse(LanternNetProtocol.TryDecodeMove("M|1|0", out _));
            Assert.AreEqual(NetMessageKind.Rematch, LanternNetProtocol.KindOf(LanternNetProtocol.EncodeRematch()));
        }

        // ---------- オンラインの部屋 ----------

        // 手番でない席・非合法な手は通らない。抜けた席は CPU が代わり、最後まで進む
        [Test]
        public void Table_ValidatesSeatsAndCpuTakesOver()
        {
            var t = new LanternTable(3, 42);
            int cur = t.CurrentSeat;
            Assert.IsFalse(t.TryApply((cur + 1) % 3, LanternMove.Place(L)));
            Assert.IsFalse(t.TryApply(cur, LanternMove.Bid(1)));
            Assert.IsTrue(t.TryApply(cur, LanternMove.Place(L)));
            Assert.IsTrue(t.Takeover(1));
            Assert.IsTrue(t.Takeover(2));
            Assert.IsFalse(t.Takeover(2));
            int guard = 0;
            while (!t.IsOver)
            {
                Assert.Less(++guard, 2000);
                Assert.AreEqual(0, t.CurrentSeat, "人間は席 0 だけ");
                Assert.IsTrue(t.TryGetAutoMove(0, out var m));
                Assert.IsTrue(t.TryApply(0, m));
            }
            var ranks = t.Ranks;
            Assert.AreEqual(0, ranks[0], "CPU に代わった席は人間より下");
            Assert.AreEqual(GameResult.WinFor(0), t.SeatResult);
            Assert.AreEqual(1, ranks[2], "あとで代わった席ほど上");
            Assert.AreEqual(2, ranks[1]);
        }

        // 部屋の局面は、席ごとに伏せて送る
        [Test]
        public void Table_SnapshotIsMaskedPerSeat()
        {
            var t = new LanternTable(4, 8);
            for (int seat = 0; seat < 4; seat++)
            {
                Assert.IsTrue(LanternNetProtocol.TryDecodeSnapshot(t.SnapshotFor(seat), out var snap));
                Assert.AreEqual(seat, snap.View.Viewer);
                Assert.IsTrue(snap.View.MyHand.All(LanternLogic.IsTile));
            }
        }

        // 画面の 1 対局(人 対 CPU): CPU は 1 手ずつ進む
        [Test]
        public void LocalCpuMatch_PlaysOneCpuMoveAtATime()
        {
            var m = new LocalCpuMatch(new Random(3), 4, 3);
            int changes = 0;
            m.SnapshotChanged += _ => changes++;
            m.StartNewGame();
            int guard = 0;
            while (!m.Snapshot.Result.IsOver)
            {
                Assert.Less(++guard, 3000);
                int before = changes;
                if (m.IsCpuTurn) m.PlayCpuTurn();
                else m.SubmitLocalMove(new LanternCpu(new Random(guard)).ChooseMove(m.Snapshot.View));
                Assert.AreEqual(before + 1, changes);
            }
        }
    }
}
