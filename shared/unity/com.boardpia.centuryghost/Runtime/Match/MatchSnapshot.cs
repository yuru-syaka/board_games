using BoardGames.Core;

namespace BoardGames.CenturyGhost
{
    /// <summary>
    /// 画面に出してよい情報だけをまとめた、あるプレイヤー視点の局面(山札の並びは含まない)。
    /// View はこれだけを見て描画するので、CPU 戦でもオンライン戦でも同じ描画処理を使える。
    /// </summary>
    public sealed class MatchSnapshot
    {
        // 見えている局面、結果、終わった理由
        public CenturyPlayerView View { get; }
        public GameResult Result { get; }
        public EndReason EndReason { get; }

        // 見えている局面の値をそのまま見せる近道
        public int Viewer => View.Viewer;
        public int CurrentPlayer => View.CurrentPlayer;
        public int Ply => View.Ply;
        public CenturyMove LastMove => View.LastMove;
        // 新しい対局の最初の局面か
        public bool IsNewGame => Ply == 0 && LastMove == null;

        public MatchSnapshot(CenturyPlayerView view, GameResult result, EndReason endReason)
        {
            View = view;
            Result = result;
            EndReason = endReason;
        }

        // 局面から山札の並びを除いて作る
        public static MatchSnapshot For(CenturyState state, int viewer) =>
            new MatchSnapshot(CenturyPlayerView.Create(state, viewer), state.Result, state.EndReason);
    }
}
