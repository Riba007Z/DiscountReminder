using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Services;

public interface IToastNotifier
{
    void ShowPriceAlert(
        TrackedItem item,
        NotificationKind kind,
        int oldPriceCents,
        int newPriceCents,
        int? discountPercent);
}
