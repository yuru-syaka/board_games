using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.GhostLantern
{
    /// <summary>ゲームの決まった数(docs/games/ghostlantern.md)。</summary>
    public static class LanternLogic
    {
        // 遊べる人数（3〜5 人）
        public const int MinPlayers = 3;
        public const int MaxPlayers = 5;
        // 1 人のタイル: ちょうちん 3、かぼちゃちょうちん 1、おばけ 1
        public const int Lamps = 3;
        public const int Pumpkins = 1;
        public const int Ghosts = 1;
        public const int TilesPerPlayer = Lamps + Pumpkins + Ghosts;
        // 成功で ★2、おどかしで ★1、★5 で勝ち
        public const int SuccessStars = 2;
        public const int ScareStars = 1;
        public const int StarsToWin = 5;
        /// <summary>このラウンド数で決着しなければ、★の多い人の勝ち。</summary>
        public const int MaxRounds = 30;

        // 遊べる人数か、タイルの種類として正しいか
        public static bool IsValidPlayerCount(int n) => n >= MinPlayers && n <= MaxPlayers;
        public static bool IsTile(int t) => t >= 0 && t < 3;

        /// <summary>めくったときのあかりの数(おばけは 0)。</summary>
        public static int LightsOf(int tile) => tile == (int)Tile.Pumpkin ? 2 : tile == (int)Tile.Lamp ? 1 : 0;

        // 最初に持つタイル
        public static IEnumerable<int> StartingTiles()
        {
            for (int i = 0; i < Lamps; i++) yield return (int)Tile.Lamp;
            for (int i = 0; i < Pumpkins; i++) yield return (int)Tile.Pumpkin;
            for (int i = 0; i < Ghosts; i++) yield return (int)Tile.Ghost;
        }
    }

    // タイルの種類（見えないタイルは -1）
    public enum Tile
    {
        /// <summary>ちょうちん: あかり 1 つ。</summary>
        Lamp,
        /// <summary>かぼちゃちょうちん: あかり 2 つ。</summary>
        Pumpkin,
        /// <summary>おばけ: めくったら挑戦は失敗。</summary>
        Ghost,
    }

    // 対局の段階
    public enum LanternPhase
    {
        /// <summary>最初の 1 枚を全員が伏せる(席の順に 1 人ずつ伏せて決める)。</summary>
        Setup,
        /// <summary>手番の人が、もう 1 枚積むか宣言する。</summary>
        Stack,
        /// <summary>宣言のせり上げ(上げるかおりる)。</summary>
        Bid,
        /// <summary>挑戦者がほかの人の山をめくる。</summary>
        Reveal,
        /// <summary>自分のおばけで失敗した挑戦者が、捨てるタイルを選ぶ。</summary>
        Discard,
        Over,
    }

    // 1 人ぶんの持ち物
    public sealed class LanternPlayer
    {
        /// <summary>手元のタイル(ほかの人から見ると -1)。</summary>
        public readonly List<int> Hand = new List<int>();
        /// <summary>伏せて積んだ山(最後がいちばん上。ほかの人から見ると、めくられていないものは -1)。</summary>
        public readonly List<int> Stack = new List<int>();
        /// <summary>山の上から何枚めくられたか。</summary>
        public int Revealed;
        // ★の数
        public int Stars;
        /// <summary>このラウンドのせり上げでおりたか。</summary>
        public bool Passed;
        /// <summary>最初の 1 枚を伏せたか(Setup の段階だけ使う)。</summary>
        public bool Decided;
        /// <summary>脱落したラウンド(0 = 残っている)。</summary>
        public int OutRound;

        // 持っているタイルの数(手元 + 山)、残っているか
        public int TileCount => Hand.Count + Stack.Count;
        public bool IsIn => OutRound == 0;

        // 写しを作る
        public LanternPlayer Clone()
        {
            var p = new LanternPlayer { Revealed = Revealed, Stars = Stars, Passed = Passed, Decided = Decided, OutRound = OutRound };
            p.Hand.AddRange(Hand);
            p.Stack.AddRange(Stack);
            return p;
        }
    }

    /// <summary>局面。ルールは局面を書き換えず、Clone してから変える。</summary>
    public sealed class LanternState
    {
        // 人数と、それぞれの持ち物
        public readonly int PlayerCount;
        public readonly LanternPlayer[] Players;

        // 何ラウンド目、段階、手番の人、ラウンドを始めた人
        public int Round = 1;
        public LanternPhase Phase = LanternPhase.Setup;
        public int CurrentPlayer = -1;
        public int StartPlayer;
        // 今の宣言(0 = まだ)とその人。挑戦者はせり上げで残った人
        public int HighBid;
        public int HighBidder = -1;
        /// <summary>めくって灯したあかりの合計(Reveal の段階)。</summary>
        public int Lights;

        // 手数、結果、シャッフルの種
        public int Ply;
        public GameResult Result = GameResult.Ongoing;
        public int Seed;

        // 画面に見せる出来事と、次の通し番号
        public readonly List<LanternEvent> Events = new List<LanternEvent>();
        public int NextSeq;

        // 人数分の持ち物を用意する
        public LanternState(int playerCount)
        {
            PlayerCount = playerCount;
            Players = new LanternPlayer[playerCount];
            for (int i = 0; i < playerCount; i++) Players[i] = new LanternPlayer();
        }

        /// <summary>場に伏せてあるタイルの合計(宣言の上限)。</summary>
        public int TilesOnTable
        {
            get
            {
                int n = 0;
                foreach (var p in Players) n += p.Stack.Count;
                return n;
            }
        }

        // 残っている人の数
        public int PlayersIn
        {
            get
            {
                int n = 0;
                foreach (var p in Players) if (p.IsIn) n++;
                return n;
            }
        }

        // 写しを作る（出来事の一覧も写す）
        public LanternState Clone()
        {
            var s = new LanternState(PlayerCount)
            {
                Round = Round, Phase = Phase, CurrentPlayer = CurrentPlayer, StartPlayer = StartPlayer, HighBid = HighBid,
                HighBidder = HighBidder, Lights = Lights, Ply = Ply, Result = Result, Seed = Seed, NextSeq = NextSeq,
            };
            for (int i = 0; i < PlayerCount; i++) s.Players[i] = Players[i].Clone();
            s.Events.AddRange(Events);
            return s;
        }

        // 出来事を足す（通し番号を振る）
        public void AddEvent(EventKind kind, int player = -1, int tile = -1, int amount = 0, int amount2 = 0) =>
            Events.Add(new LanternEvent(NextSeq++, kind, player, tile, amount, amount2));
    }

    // 出来事の種類
    public enum EventKind
    {
        /// <summary>ラウンド開始(Player = 始める人、Amount = 何ラウンド目)。</summary>
        RoundStart,
        /// <summary>Player が 1 枚伏せた(中身は出さない。Amount = その人の山の枚数)。</summary>
        Placed,
        /// <summary>Player が宣言した・上げた(Amount = あかりの数)。</summary>
        Bid,
        /// <summary>Player がおりた。</summary>
        Passed,
        /// <summary>挑戦が始まった(Player = 挑戦者、Amount = 宣言)。</summary>
        Challenge,
        /// <summary>めくった(Player = 挑戦者、Tile、Amount = 山の持ち主、Amount2 = ここまでのあかり)。</summary>
        Flipped,
        /// <summary>挑戦成功(Player = 挑戦者、Amount = 今の★)。</summary>
        Success,
        /// <summary>おどかした(Player = おばけの持ち主、Amount = 挑戦者、Amount2 = 持ち主の今の★)。</summary>
        Scared,
        /// <summary>Player がタイルを 1 枚失った(何かは出さない。Amount = 残りの枚数)。</summary>
        Lost,
        /// <summary>Player が脱落した。</summary>
        Out,
        /// <summary>対局終了。</summary>
        GameEnd,
    }

    /// <summary>画面に見せる出来事。すべて全員に見える内容だけを入れる。</summary>
    public readonly struct LanternEvent
    {
        // 通し番号、種類、だれの、どのタイル、数（2 つ）
        public readonly int Seq;
        public readonly EventKind Kind;
        public readonly int Player;
        public readonly int Tile;
        public readonly int Amount;
        public readonly int Amount2;

        // 値を覚える
        public LanternEvent(int seq, EventKind kind, int player, int tile, int amount, int amount2)
        {
            Seq = seq;
            Kind = kind;
            Player = player;
            Tile = tile;
            Amount = amount;
            Amount2 = amount2;
        }

        // ログやテストで読みやすい文字にする
        public override string ToString() => $"#{Seq} {Kind} p{Player} t{Tile} a{Amount}/{Amount2}";
    }

    // 手の種類
    public enum MoveKind
    {
        /// <summary>手元のタイルを 1 枚伏せる(A = タイルの種類)。</summary>
        Place,
        /// <summary>宣言する・上げる(A = あかりの数)。</summary>
        Bid,
        /// <summary>せり上げからおりる。</summary>
        Pass,
        /// <summary>ほかの人の山のいちばん上をめくる(A = 山の持ち主)。</summary>
        Flip,
        /// <summary>自分のおばけで失敗したとき、捨てるタイルを選ぶ(A = タイルの種類)。</summary>
        Discard,
    }

    // 手（種類と値）
    public readonly struct LanternMove : IEquatable<LanternMove>
    {
        // 種類と値
        public readonly MoveKind Kind;
        public readonly int A;

        LanternMove(MoveKind kind, int a)
        {
            Kind = kind;
            A = a;
        }

        // 手を作る近道
        public static LanternMove Place(int tile) => new LanternMove(MoveKind.Place, tile);
        public static LanternMove Bid(int lights) => new LanternMove(MoveKind.Bid, lights);
        public static LanternMove Pass => new LanternMove(MoveKind.Pass, -1);
        public static LanternMove Flip(int owner) => new LanternMove(MoveKind.Flip, owner);
        public static LanternMove Discard(int tile) => new LanternMove(MoveKind.Discard, tile);

        /// <summary>通信から作る(合法かどうかはルールが判断する)。</summary>
        public static LanternMove Create(MoveKind kind, int a) => new LanternMove(kind, a);

        // 中身がすべて同じなら同じ手
        public bool Equals(LanternMove o) => Kind == o.Kind && A == o.A;
        public override bool Equals(object obj) => obj is LanternMove m && Equals(m);
        public override int GetHashCode() => (int)Kind * 397 ^ A;
        public override string ToString() => $"{Kind}({A})";
    }
}
