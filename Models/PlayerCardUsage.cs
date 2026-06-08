using System;
using System.Collections.Generic;

namespace CoderBunny_API1.Models;

public partial class PlayerCardUsage
{
    public int UsageId { get; set; }

    public int MoveId { get; set; }

    public int PlayerId { get; set; }

    public int GameId { get; set; }

    public int CardId { get; set; }

    public int QuantityUsed { get; set; }

    public DateTime UsedAt { get; set; }

    public bool? IsFunction { get; set; }

    public virtual CardMaster Card { get; set; } = null!;

    public virtual Game Game { get; set; } = null!;

    public virtual GameMove Move { get; set; } = null!;

    public virtual Player Player { get; set; } = null!;
}
