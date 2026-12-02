namespace SchoolOS.Application.Finance;

/// <summary>
/// Actor information supplied by the API so finance rules can enforce approval levels
/// (Q3: discounts need Accountant + Admin approval; refunds need an approver).
/// </summary>
public interface IFinanceActor
{
    Guid? UserId { get; }

    /// <summary>School/Super admin — may approve discounts and refunds.</summary>
    bool CanApproveDiscounts { get; }

    bool CanApproveRefunds { get; }
}
