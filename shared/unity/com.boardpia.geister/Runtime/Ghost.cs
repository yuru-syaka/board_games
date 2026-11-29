namespace BoardGames.Geister
{
    // おばけの種類（分からない・善玉・悪玉）
    public enum GhostType
    {
        Unknown,
        Good,
        Evil,
    }

    // おばけの居場所（盤上・取られた・脱出した）
    public enum GhostStatus
    {
        OnBoard,
        Captured,
        Escaped,
    }

    /// <summary>おばけ 1 体の不変データ。Id は対局中ずっと同じ。</summary>
    public readonly struct Ghost
    {
        // 番号、持ち主、種類、位置、居場所
        public readonly int Id;
        public readonly int Owner;
        public readonly GhostType Type;
        public readonly int X;
        public readonly int Y;
        public readonly GhostStatus Status;

        public Ghost(int id, int owner, GhostType type, int x, int y, GhostStatus status)
        {
            Id = id;
            Owner = owner;
            Type = type;
            X = x;
            Y = y;
            Status = status;
        }

        // 盤上にいるか
        public bool IsOnBoard => Status == GhostStatus.OnBoard;

        // 位置・居場所・種類だけを変えた写しを作る
        public Ghost MovedTo(int x, int y) => new Ghost(Id, Owner, Type, x, y, Status);
        public Ghost WithStatus(GhostStatus status) => new Ghost(Id, Owner, Type, X, Y, status);
        public Ghost WithType(GhostType type) => new Ghost(Id, Owner, type, X, Y, Status);

        // ログやテストで読みやすい文字にする
        public override string ToString() => $"#{Id} P{Owner} {Type} ({X},{Y}) {Status}";
    }
}
