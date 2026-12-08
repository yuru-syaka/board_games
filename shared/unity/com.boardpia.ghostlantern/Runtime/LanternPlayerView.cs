using System;
using System.Collections.Generic;
using System.Linq;
using BoardGames.Core;

namespace BoardGames.GhostLantern
{
    /// <summary>
    /// あるプレイヤー(Viewer)から見た局面。ほかの人の手元のタイルと、めくられていない山のタイルは伏せる。
    /// 画面と CPU にはこれだけを渡す。
    /// </summary>
    public sealed class LanternPlayerView
    {
        // 画面・通信に渡す出来事の数（新しいものから）
        public const int RecentEventCount = 120;

        // 合法手を調べるためのルールと、伏せ済みの局面
        static readonly LanternRules Rules = new LanternRules();
        readonly LanternState _state;

        // だれから見たものか、新しい出来事
        public int Viewer { get; }
        public IReadOnlyList<LanternEvent> Events { get; }

        LanternPlayerView(LanternState masked, int viewer, IReadOnlyList<LanternEvent> events)
        {
            _state = masked;
            Viewer = viewer;
            Events = events;
        }

        public static LanternPlayerView Create(LanternState state, int viewer)
        {
            if (viewer < 0 || viewer >= state.PlayerCount) throw new ArgumentOutOfRangeException(nameof(viewer));
            var s = state.Clone();
            // シャッフルの種(失うタイルが分かってしまう)と、ほかの人の見えないタイルを伏せる
            s.Seed = 0;
            for (int i = 0; i < s.PlayerCount; i++)
            {
                if (i == viewer) continue;
                var p = s.Players[i];
                for (int k = 0; k < p.Hand.Count; k++) p.Hand[k] = -1;
                for (int k = 0; k < p.Stack.Count - p.Revealed; k++) p.Stack[k] = -1;
            }
            var events = state.Events.Skip(Math.Max(0, state.Events.Count - RecentEventCount)).ToList();
            s.Events.Clear();
            return new LanternPlayerView(s, viewer, events);
        }

        // 通信で受け取った、伏せ済みの局面から作る
        public static LanternPlayerView FromMasked(LanternState masked, int viewer, IReadOnlyList<LanternEvent> events) =>
            new LanternPlayerView(masked, viewer, events);

        // 一番新しい出来事の番号、伏せ済みの局面
        public int LastEventSeq => Events.Count > 0 ? Events[Events.Count - 1].Seq : -1;
        public LanternState Masked => _state;

        // 伏せ済みの局面の値をそのまま見せる近道
        public int PlayerCount => _state.PlayerCount;
        public int Round => _state.Round;
        public LanternPhase Phase => _state.Phase;
        public int CurrentPlayer => _state.CurrentPlayer;
        public int StartPlayer => _state.StartPlayer;
        public int HighBid => _state.HighBid;
        public int HighBidder => _state.HighBidder;
        public int Lights => _state.Lights;
        public int TilesOnTable => _state.TilesOnTable;
        public int Ply => _state.Ply;
        public GameResult Result => _state.Result;
        // 自分の番か
        public bool IsMyTurn => !_state.Result.IsOver && _state.CurrentPlayer == Viewer;

        // 席ごとの★・手元の枚数・山・めくられた枚数・おりたか・残っているか・伏せ終えたか
        public int Stars(int p) => _state.Players[p].Stars;
        public int HandCount(int p) => _state.Players[p].Hand.Count;
        public int TileCount(int p) => _state.Players[p].TileCount;
        public IReadOnlyList<int> Stack(int p) => _state.Players[p].Stack;
        public int Revealed(int p) => _state.Players[p].Revealed;
        public bool HasPassed(int p) => _state.Players[p].Passed;
        public bool IsIn(int p) => _state.Players[p].IsIn;
        public bool HasDecided(int p) => _state.Players[p].Decided;
        // 自分の手元のタイル
        public IReadOnlyList<int> MyHand => _state.Players[Viewer].Hand;

        /// <summary>山の上から k 枚目(0 = いちばん上)のタイル。見えなければ -1。</summary>
        public int StackTileFromTop(int p, int k)
        {
            var st = _state.Players[p].Stack;
            return k >= 0 && k < st.Count ? st[st.Count - 1 - k] : -1;
        }

        // 今の順位（0 = 1 位）
        public int[] Ranking() => LanternRules.Ranking(_state);

        // 自分の番の合法手
        public IReadOnlyList<LanternMove> GetLegalMoves() =>
            IsMyTurn ? Rules.GetLegalMoves(_state) : (IReadOnlyList<LanternMove>)Array.Empty<LanternMove>();

        // 自分の番で、その手が合法か
        public bool IsLegal(LanternMove move) => IsMyTurn && Rules.IsLegal(_state, move);
    }
}
