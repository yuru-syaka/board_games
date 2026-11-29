using System;
using System.Linq;
using BoardGames.Core;
using NUnit.Framework;

namespace BoardGames.GhostPush.Tests
{
    // ゴースト・プッシュのルールのテスト
    public class PushRulesTests
    {
        // ルール
        static readonly PushRules Rules = new PushRules();

        // (x, y) からマス番号を作る近道
        static int I(int x, int y) => PushBoard.Index(x, y);

        /// <summary>
        /// 図から局面を作る。行は上(y=0)から。'.' 空き、'o' P0、'O' P0 の親分、'x' P1、'X' P1 の親分、'#' 墓穴。
        /// </summary>
        static PushState Board(string[] rows, int current = 0, int lost0 = 0, int lost1 = 0, int ply = 10)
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
            return new PushState(cells, hole, new[] { lost0, lost1 }, 0, current, ply, GameResult.Ongoing, EndReason.None, null,
                Cell.Empty, "");
        }

        // 最初は 5 体ずつ並び、親分は真ん中、墓穴は盤の中央
        [Test]
        public void Setup_PutsFiveGhostsEachWithBossInTheMiddleAndHoleInTheCenter()
        {
            var s = PushSetup.Create(1);
            Assert.AreEqual(5, PushBoard.CountOf(s.Cells, 0));
            Assert.AreEqual(5, PushBoard.CountOf(s.Cells, 1));
            Assert.AreEqual(Cell.Boss0, s.At(2, 4));
            Assert.AreEqual(Cell.Boss1, s.At(2, 0));
            Assert.AreEqual(I(2, 2), s.Hole);
            Assert.AreEqual(1, s.CurrentPlayer);
            Assert.AreEqual(1, s.FirstPlayer);
            Assert.IsFalse(s.Result.IsOver);
        }

        // 先手はおばけの手と墓穴の手を指せる
        [Test]
        public void Setup_FirstPlayerHasGhostAndHoleMoves()
        {
            var s = PushSetup.Create(0);
            var moves = Rules.GetLegalMoves(s);
            // 5 体が上に進める + 横に押す 8 通り(列の端の自分のおばけが落ちる。損だが指せる) + 墓穴が 4 方向
            Assert.AreEqual(5 + 8 + 4, moves.Count);
            Assert.IsTrue(moves.Contains(PushMove.Hole(I(2, 2), Dir.Up)));
        }

        // おばけは自分から盤の外や墓穴へは歩けない
        [Test]
        public void Ghost_CannotWalkOffTheBoardOrIntoTheHole()
        {
            var s = Board(new[] { ".....", ".....", ".o#..", ".....", "o...." });
            Assert.IsFalse(Rules.IsLegal(s, PushMove.Ghost(I(0, 4), Dir.Left)));
            Assert.IsFalse(Rules.IsLegal(s, PushMove.Ghost(I(0, 4), Dir.Down)));
            Assert.IsFalse(Rules.IsLegal(s, PushMove.Ghost(I(1, 2), Dir.Right)));
            Assert.IsTrue(Rules.IsLegal(s, PushMove.Ghost(I(1, 2), Dir.Up)));
        }

        // おばけは空きマスに動ける
        [Test]
        public void Ghost_MovesIntoAnEmptyCell()
        {
            var s = Board(new[] { "....X", ".....", "..#..", ".o...", "O...." });
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(1, 3), Dir.Right));
            Assert.AreEqual(Cell.Empty, t.At(1, 3));
            Assert.AreEqual(Cell.Ghost0, t.At(2, 3));
            Assert.AreEqual(1, t.CurrentPlayer);
            Assert.AreEqual(Cell.Empty, t.LastFallen);
        }

        // 押すと前の列がまとめてずれる
        [Test]
        public void Push_ShiftsTheWholeLine()
        {
            var s = Board(new[] { "....X", ".....", "ox.x.", ".....", "O..#." });
            // o x . x . → o が右へ: x が押されて 1 マス右へ(空きで止まる)
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(0, 2), Dir.Right));
            Assert.AreEqual(Cell.Empty, t.At(0, 2));
            Assert.AreEqual(Cell.Ghost0, t.At(1, 2));
            Assert.AreEqual(Cell.Ghost1, t.At(2, 2));
            Assert.AreEqual(Cell.Ghost1, t.At(3, 2));
            Assert.AreEqual(0, t.LostOf(1));
        }

        // 盤の端から押し出されると、列の先頭のおばけが落ちる
        [Test]
        public void Push_OffTheEdgeRemovesTheFrontGhost()
        {
            var s = Board(new[] { "....X", ".....", "..oxx", ".....", "O..#." });
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(2, 2), Dir.Right));
            Assert.AreEqual(Cell.Ghost0, t.At(3, 2));
            Assert.AreEqual(Cell.Ghost1, t.At(4, 2));
            Assert.AreEqual(Cell.Ghost1, t.LastFallen);
            Assert.AreEqual(1, t.LostOf(1));
            Assert.IsFalse(t.Result.IsOver);
        }

        // 墓穴に押し込むとおばけが落ち、墓穴は残る
        [Test]
        public void Push_IntoTheHoleRemovesTheGhostAndTheHoleStays()
        {
            var s = Board(new[] { "....X", ".....", "ox#..", ".....", "O...." });
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(0, 2), Dir.Right));
            Assert.AreEqual(Cell.Ghost0, t.At(1, 2));
            Assert.AreEqual(Cell.Empty, t.At(2, 2));
            Assert.AreEqual(I(2, 2), t.Hole);
            Assert.AreEqual(1, t.LostOf(1));
        }

        // 押す列は墓穴のところで止まる
        [Test]
        public void Push_LineStopsAtTheHole()
        {
            // o x # x : 押すと先頭の x(2 番目のマス)が墓穴に落ち、墓穴の先の x は動かない
            var s = Board(new[] { "....X", ".....", "ox#x.", ".....", "O...." });
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(0, 2), Dir.Right));
            Assert.AreEqual(Cell.Ghost1, t.At(3, 2));
            Assert.AreEqual(1, t.LostOf(1));
        }

        // 親分が落ちたらすぐ負け
        [Test]
        public void BossFalling_LosesAtOnce()
        {
            // P0 の o が右へ押して、P1 の親分を盤の外へ(失ったのは 1 体目でも、親分なら負け)
            var s = Board(new[] { "...oX", ".....", "..#..", ".....", "O...." });
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(3, 0), Dir.Right));
            Assert.AreEqual(GameResult.WinFor(0), t.Result);
            Assert.AreEqual(EndReason.BossFell, t.EndReason);
            Assert.AreEqual(Cell.Boss1, t.LastFallen);
            Assert.AreEqual(1, t.LostOf(1));
        }

        // 2 体目を失ったら負け
        [Test]
        public void SecondLostGhost_Loses()
        {
            var s = Board(new[] { "...ox", ".....", "..#..", ".....", "O...X" }, lost1: 1);
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(3, 0), Dir.Right));
            Assert.AreEqual(GameResult.WinFor(0), t.Result);
            Assert.AreEqual(EndReason.TwoFell, t.EndReason);
            Assert.AreEqual(2, t.LostOf(1));
        }

        // 自分のおばけを押し出しても、自分の失った数になる
        [Test]
        public void PushingYourOwnGhostOff_CountsAgainstYou()
        {
            var s = Board(new[] { "....X", ".....", "..#oo", ".....", "O...." }, lost0: 1);
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(3, 2), Dir.Right));
            Assert.AreEqual(GameResult.WinFor(1), t.Result);
            Assert.AreEqual(EndReason.TwoFell, t.EndReason);
        }

        // 墓穴は空きマスにだけ動く
        [Test]
        public void Hole_MovesOnlyToEmptyCells()
        {
            var s = Board(new[] { "....X", ".....", ".x#..", ".....", "O...." });
            Assert.IsFalse(Rules.IsLegal(s, PushMove.Hole(I(2, 2), Dir.Left)));
            var t = Rules.ApplyMove(s, PushMove.Hole(I(2, 2), Dir.Up));
            Assert.AreEqual(I(2, 1), t.Hole);
            Assert.AreEqual(Cell.Ghost1, t.At(1, 2));
        }

        // 相手の直前の手をすぐ戻す手は指せない
        [Test]
        public void UndoingTheOpponentsLastMove_IsNotAllowed()
        {
            var s = PushSetup.Create(0);
            var t = Rules.ApplyMove(s, PushMove.Hole(I(2, 2), Dir.Up)); // P0 が墓穴を上へ
            Assert.IsFalse(Rules.IsLegal(t, PushMove.Hole(I(2, 1), Dir.Down)), "P1 は墓穴をすぐ戻せない");
            Assert.IsTrue(Rules.IsLegal(t, PushMove.Hole(I(2, 1), Dir.Left)));
            var u = Rules.ApplyMove(t, PushMove.Hole(I(2, 1), Dir.Left));
            Assert.IsFalse(Rules.IsLegal(u, PushMove.Hole(I(1, 1), Dir.Right)), "P0 も、P1 の直前の手をすぐ戻せない");
            Assert.IsTrue(Rules.IsLegal(u, PushMove.Hole(I(1, 1), Dir.Down)));
            var v = Rules.ApplyMove(u, PushMove.Hole(I(1, 1), Dir.Down));
            Assert.IsTrue(Rules.IsLegal(v, PushMove.Hole(I(1, 2), Dir.Right)), "2 手前の局面とは違うので、墓穴を右へ動かせる");
        }

        // 手数の上限では、失った数が少ない方の勝ち
        [Test]
        public void TurnLimit_FewerLostGhostsWins()
        {
            var s = Board(new[] { "x...X", ".....", "..#..", ".....", "O...o" }, lost0: 0, lost1: 1, ply: PushBoard.MaxPlies - 1);
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(4, 4), Dir.Up));
            Assert.AreEqual(EndReason.TurnLimit, t.EndReason);
            Assert.AreEqual(GameResult.WinFor(0), t.Result);
        }

        // 失った数が同じなら引き分け
        [Test]
        public void TurnLimit_SameLossesIsADraw()
        {
            var s = Board(new[] { "x...X", ".....", "..#..", ".....", "O...o" }, ply: PushBoard.MaxPlies - 1);
            var t = Rules.ApplyMove(s, PushMove.Ghost(I(4, 4), Dir.Up));
            Assert.AreEqual(GameResult.Draw, t.Result);
        }

        // 不正な手は例外
        [Test]
        public void IllegalMove_Throws()
        {
            var s = PushSetup.Create(0);
            Assert.Throws<ArgumentException>(() => Rules.ApplyMove(s, PushMove.Ghost(I(2, 0), Dir.Down)));
            Assert.IsEmpty(s.GetLegalMoves(1));
        }

        // でたらめに指しても、おばけの数の計算が合う
        [Test]
        public void RandomGames_KeepTheGhostCountsConsistent()
        {
            var rng = new Random(7);
            for (int g = 0; g < 200; g++)
            {
                var s = PushSetup.CreateRandom(rng);
                while (!s.Result.IsOver)
                {
                    var moves = Rules.GetLegalMoves(s);
                    Assert.IsNotEmpty(moves);
                    s = Rules.ApplyMove(s, moves[rng.Next(moves.Count)]);
                    for (int p = 0; p < 2; p++)
                        Assert.AreEqual(PushBoard.GhostsPerPlayer, PushBoard.CountOf(s.Cells, p) + s.LostOf(p));
                    Assert.AreEqual(Cell.Empty, s.Cells[s.Hole]);
                }
                Assert.LessOrEqual(s.Ply, PushBoard.MaxPlies);
            }
        }
    }
}
