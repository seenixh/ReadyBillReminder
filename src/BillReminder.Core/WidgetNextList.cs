namespace BillReminder.Core;

/// <summary>Sizing rules for the desktop widget's "Next 30 days" list.</summary>
public static class WidgetNextList
{
    /// <summary>
    /// How many bills the list shows after its resize bar is dragged <paramref name="pixelsMoved"/> (down is
    /// positive): a whole number of rows, from 0 (the list is hidden) up to <paramref name="mostRows"/>.
    /// </summary>
    public static int RowsAfterDrag(int startRows, double pixelsMoved, double pixelsPerRow, int mostRows)
    {
        int most = Math.Max(mostRows, 0);
        if (!double.IsFinite(pixelsMoved) || !(pixelsPerRow > 0)) return Math.Clamp(startRows, 0, most);
        double moved = Math.Round(pixelsMoved / pixelsPerRow, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(startRows + moved, 0, most);
    }
}
