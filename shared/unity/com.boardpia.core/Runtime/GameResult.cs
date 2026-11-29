namespace BoardGames.Core
{
    // 対局の状態（続いている・だれかの勝ち・引き分け）
    public enum GameStatus
    {
        Ongoing,
        Win,
        Draw,
    }

    /// <summary>対局結果。Winner は Status == Win のときだけ有効(それ以外は -1)。</summary>
    public readonly struct GameResult
    {
        // 状態
        public readonly GameStatus Status;
        // 勝った人の番号（0 か 1 など。勝ち以外は -1）
        public readonly int Winner;

        // 外からは下の Ongoing・Draw・WinFor で作る
        GameResult(GameStatus status, int winner)
        {
            Status = status;
            Winner = winner;
        }

        // よく使う結果を作る近道
        public static GameResult Ongoing => new GameResult(GameStatus.Ongoing, -1);
        public static GameResult Draw => new GameResult(GameStatus.Draw, -1);
        public static GameResult WinFor(int player) => new GameResult(GameStatus.Win, player);

        // もう終わったか
        public bool IsOver => Status != GameStatus.Ongoing;

        // ログやテストで読みやすい文字にする
        public override string ToString() => Status == GameStatus.Win ? $"Win(P{Winner})" : Status.ToString();
    }
}
