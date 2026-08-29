namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 能力（招式）的類型。決定「判定生效的那一瞬間會發生什麼事」，
    /// 前搖 / 判定 / 後搖的節奏與位移則由各能力自己的三個階段設定。
    /// </summary>
    public enum UnitAbilityKind
    {
        /// <summary>近身攻擊：在身體前方開一個傷害判定框（揮砍、啄擊、踢擊）。</summary>
        MeleeStrike = 0,

        /// <summary>遠程投射：生成投射物 Prefab 往目標方向飛（可設連發數與散射角）。</summary>
        Projectile = 1,

        /// <summary>衝刺撞擊：快速往前位移，位移期間開判定（衝撞、突進斬）。</summary>
        Dash = 2,

        /// <summary>跳撲：往目標方向跳出拋物線，落地或判定時間內造成傷害。</summary>
        LeapAttack = 3,

        /// <summary>範圍爆發：以自身為中心開一個大判定（震地波、吼叫衝擊）。</summary>
        AreaBurst = 4,

        /// <summary>召喚：生成小怪 / 分身 Prefab（Boss 常用）。</summary>
        Summon = 5,

        /// <summary>自我增益：一段時間內提升移動速度與傷害（狂暴）。</summary>
        SelfBuff = 6,

        /// <summary>治療：回復自身生命（或補血給隊長，視 Prefab 掛接而定）。</summary>
        Heal = 7,
    }
}
