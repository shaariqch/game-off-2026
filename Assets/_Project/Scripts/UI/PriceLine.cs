using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// A price drawn as a line: the small one in each list row, and the selected type's along the timeline, where it
/// also has a dashed forecast, marks where the player bought and sold, and a faint line at what they paid.
/// </summary>
/// <remarks>Points are 0 to 1 across and up the element. Drawn in the inherited text colour unless set.</remarks>
public class PriceLine : VisualElement
{
    public readonly List<Vector2> past = new List<Vector2>();
    public readonly List<Vector2> ahead = new List<Vector2>();
    /// <summary>Trades: where, and whether it was a buy.</summary>
    public readonly List<(Vector2 at, bool buy)> marks = new List<(Vector2, bool)>();
    /// <summary>Height of the average-cost line, 0 to 1, or below 0 for none.</summary>
    public float cost = -1f;
    public float width = 1.5f;
    public Color markColour = new Color(0.89f, 0.72f, 0.4f);
    public Color costColour = new Color(0.89f, 0.72f, 0.4f, 0.45f);
    /// <summary>The forecast's share of the line's colour.</summary>
    public float aheadAlpha = 0.7f;

    public PriceLine()
    {
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    void Draw(MeshGenerationContext context)
    {
        var rect = contentRect;
        if (rect.width <= 0f || rect.height <= 0f)
            return;
        var painter = context.painter2D;
        var colour = resolvedStyle.color;
        Vector2 P(Vector2 v) => new Vector2(rect.x + v.x * rect.width, rect.yMax - v.y * rect.height);

        painter.lineJoin = LineJoin.Round;
        painter.lineCap = LineCap.Round;
        if (cost >= 0f)
        {
            painter.strokeColor = costColour;
            painter.lineWidth = 1f;
            painter.BeginPath();
            painter.MoveTo(P(new Vector2(0f, cost)));
            painter.LineTo(P(new Vector2(1f, cost)));
            painter.Stroke();
        }
        if (past.Count >= 2)
        {
            painter.strokeColor = colour;
            painter.lineWidth = width;
            painter.BeginPath();
            painter.MoveTo(P(past[0]));
            for (int i = 1; i < past.Count; i++)
                painter.LineTo(P(past[i]));
            painter.Stroke();
        }
        if (ahead.Count >= 2)
            Dashed(painter, ahead, P, new Color(colour.r, colour.g, colour.b, colour.a * aheadAlpha), 5f, 4f);
        if (past.Count > 0)
        {
            // the price now, at the end of the line
            painter.fillColor = colour;
            painter.BeginPath();
            painter.Arc(P(past[past.Count - 1]), width + 1.5f, 0f, 360f);
            painter.Fill();
        }
        foreach (var (at, buy) in marks)
        {
            // a buy is a triangle under the line pointing up at it, a sale one above pointing down
            var p = P(at);
            float s = 5f, gap = 3f;
            painter.fillColor = markColour;
            painter.BeginPath();
            if (buy)
            {
                painter.MoveTo(p + new Vector2(0f, gap));
                painter.LineTo(p + new Vector2(s, gap + s * 1.5f));
                painter.LineTo(p + new Vector2(-s, gap + s * 1.5f));
            }
            else
            {
                painter.MoveTo(p - new Vector2(0f, gap));
                painter.LineTo(p - new Vector2(s, gap + s * 1.5f));
                painter.LineTo(p - new Vector2(-s, gap + s * 1.5f));
            }
            painter.ClosePath();
            painter.Fill();
        }
    }

    static void Dashed(Painter2D painter, List<Vector2> points, System.Func<Vector2, Vector2> toPanel, Color colour,
        float dash, float gap)
    {
        painter.strokeColor = colour;
        painter.lineWidth = 1.5f;
        painter.lineCap = LineCap.Butt;
        float along = 0f;
        bool drawing = true;
        var from = toPanel(points[0]);
        painter.BeginPath();
        painter.MoveTo(from);
        for (int i = 1; i < points.Count; i++)
        {
            var to = toPanel(points[i]);
            float length = Vector2.Distance(from, to);
            float done = 0f;
            while (length - done > 1e-3f)
            {
                float left = (drawing ? dash : gap) - along;
                float step = Mathf.Min(left, length - done);
                done += step;
                along += step;
                var point = Vector2.Lerp(from, to, done / length);
                if (drawing) painter.LineTo(point);
                else painter.MoveTo(point);
                if (along >= (drawing ? dash : gap) - 1e-3f)
                {
                    along = 0f;
                    drawing = !drawing;
                }
            }
            from = to;
        }
        painter.Stroke();
    }
}
