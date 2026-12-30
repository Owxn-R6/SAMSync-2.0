namespace SamSyncOrbit.SharedData.Entities;

/// <summary>
/// One line of a statement of work's history (db/141). Lines are only ever added: the database refuses to change or delete
/// one. What was agreed is worked out from them. KEEP IN STEP: Kinds and ItemTypes with db/141, db/168, SowCard.tsx and ORBIT's sow.js.
/// </summary>
public sealed class SamSowLine
{
    public const string Signed = "Signed", Agreed = "Agreed", Added = "Added", LeftOut = "Left out", NotIncluded = "Not included", SignedOff = "Signed off", TakenBack = "Taken back";
    public static readonly string[] Kinds = [Signed, Agreed, Added, LeftOut, NotIncluded, SignedOff, TakenBack];
    public static readonly string[] ItemTypes = ["Devices", "Extenders", "Connector", "Other", "Platform", "SSO"];

    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    /// <summary>db/168: a change after work has started is a new version of the SOW.</summary>
    public int Version { get; set; } = 1;
    public string Kind { get; set; } = Agreed;
    /// <summary>Empty for Signed, Signed off and Taken back, which are about the whole SOW or another line.</summary>
    public string ItemType { get; set; } = string.Empty;
    public string Item { get; set; } = string.Empty;
    public int? Quantity { get; set; }
    /// <summary>db/170: hours for this item, for Extenders for each one. Null means the usual hours.</summary>
    public decimal? Hours { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateOnly HappenedOn { get; set; }
    /// <summary>The customer's contact who agreed it. Never a typed name, so removing their personal details works (db/140).</summary>
    public Guid? AgreedByContactId { get; set; }
    public Guid? TakesBackId { get; set; }
    /// <summary>Set by the database, whatever is sent.</summary>
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid RecordedByUserId { get; set; }
}
