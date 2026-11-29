// SoundComfort - dashboard grid: tiles of 1..N columns, packed in rows of equal height.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace SoundComfort.App.Controls;

/// <summary>
/// Lays tiles out on a grid of <see cref="Columns"/> equal columns. Each tile spans a number of
/// columns that depends on the layout (wide: 4 columns, medium: 2, narrow: 1). Tiles fill rows
/// left to right; every tile in a row gets the height of the tallest one, so edges line up.
/// </summary>
internal sealed class TileGrid : Panel
{
    private readonly Dictionary<UIElement, (int Wide, int Medium)> _spans = new();
    private int _columns = 4;

    public double Gap { get; set; } = 14;

    public int Columns
    {
        get => _columns;
        set { if (_columns != value) { _columns = Math.Max(1, value); InvalidateMeasure(); } }
    }

    public void Add(UIElement tile, int wideSpan, int mediumSpan)
    {
        _spans[tile] = (wideSpan, mediumSpan);
        Children.Add(tile);
    }

    private int SpanOf(UIElement e)
    {
        var (wide, medium) = _spans.TryGetValue(e, out var s) ? s : (1, 1);
        int span = _columns >= 4 ? wide : _columns >= 2 ? medium : 1;
        return Math.Clamp(span, 1, _columns);
    }

    private double ColumnWidth(double width) => Math.Max(0, (width - Gap * (_columns - 1)) / _columns);

    private IEnumerable<(UIElement Tile, int Row, int Col, int Span)> Pack()
    {
        int row = 0, col = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            int span = SpanOf(child);
            if (col + span > _columns) { row++; col = 0; }
            yield return (child, row, col, span);
            col += span;
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 1100 : available.Width;
        double cw = ColumnWidth(width);
        var rowHeights = new List<double>();
        foreach (var (tile, row, _, span) in Pack())
        {
            tile.Measure(new Size(cw * span + Gap * (span - 1), double.PositiveInfinity));
            while (rowHeights.Count <= row) rowHeights.Add(0);
            rowHeights[row] = Math.Max(rowHeights[row], tile.DesiredSize.Height);
        }
        double h = 0;
        foreach (var r in rowHeights) h += r;
        h += Gap * Math.Max(0, rowHeights.Count - 1);
        return new Size(width, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double cw = ColumnWidth(final.Width);
        var placed = new List<(UIElement Tile, int Row, int Col, int Span)>(Pack());
        var rowHeights = new List<double>();
        foreach (var (tile, row, _, _) in placed)
        {
            while (rowHeights.Count <= row) rowHeights.Add(0);
            rowHeights[row] = Math.Max(rowHeights[row], tile.DesiredSize.Height);
        }
        var rowTops = new double[rowHeights.Count];
        for (int r = 1; r < rowTops.Length; r++) rowTops[r] = rowTops[r - 1] + rowHeights[r - 1] + Gap;
        foreach (var (tile, row, col, span) in placed)
        {
            double x = col * (cw + Gap);
            tile.Arrange(new Rect(x, rowTops[row], cw * span + Gap * (span - 1), rowHeights[row]));
        }
        return final;
    }
}
