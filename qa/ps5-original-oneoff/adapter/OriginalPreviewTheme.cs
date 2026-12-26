using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;

namespace PS5WindowsHub;

internal static class PreviewTheme
{
    internal static readonly Color Canvas = Color.FromArgb(12, 19, 31);
    internal static readonly Color Surface = Color.FromArgb(22, 33, 50);
    internal static readonly Color Field = Color.FromArgb(10, 20, 34);
    internal static readonly Color Text = Color.FromArgb(239, 246, 255);
    internal static readonly Color Muted = Color.FromArgb(174, 193, 214);
    internal static readonly Color Border = Color.FromArgb(59, 82, 109);
    internal static readonly Color Accent = Color.FromArgb(87, 181, 244);
    internal static readonly Color Primary = Color.FromArgb(20, 87, 158);
    internal static readonly Color PrimaryHover = Color.FromArgb(23, 106, 188);
    internal static readonly Color Secondary = Color.FromArgb(42, 59, 82);
    internal static readonly Color SecondaryHover = Color.FromArgb(53, 77, 104);
    internal static readonly Color ActiveNav = Color.FromArgb(31, 65, 101);
    internal static readonly Color Notice = Color.FromArgb(34, 52, 72);
    internal static readonly Color BadgeSurface = Color.FromArgb(66, 49, 25);
    internal static readonly Color BadgeText = Color.FromArgb(255, 220, 155);
    internal static readonly Color DisabledSurface = Color.FromArgb(41, 52, 69);
    internal static readonly Color DisabledText = Color.FromArgb(176, 191, 209);

    internal static double Contrast(Color a, Color b)
    {
        static double Luminance(Color color)
        {
            static double Linear(byte value) { var s = value / 255.0; return s <= .04045 ? s / 12.92 : Math.Pow((s+.055)/1.055, 2.4); }
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }
        var x = Luminance(a); var y = Luminance(b);
        return (Math.Max(x,y)+.05) / (Math.Min(x,y)+.05);
    }

    internal static TableLayoutPanel DiagnosticCard(string titleName, string title, string subtitleName, string subtitle,
        string pathCaption, string reportCaption, TextBox path, TextBox report, Button choose, Button primary, Button copy)
    {
        var card = new TableLayoutPanel { Name = titleName + "Card", Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 7,
            Padding = new Padding(18, 12, 18, 16), BackColor = Surface, Margin = new Padding(0) };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Label LabelFor(string name, string text, Font font, Color color) => new() { Name = name, Text = text,
            Dock = DockStyle.Fill, Font = font, ForeColor = color, TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(4,0,4,0), RightToLeft = RightToLeft.Yes };
        void Wide(Control c, int row) { card.Controls.Add(c, 0, row); card.SetColumnSpan(c, 3); }
        Wide(LabelFor(titleName, title, new Font("Segoe UI", 18F, FontStyle.Bold), Text), 0);
        Wide(LabelFor(subtitleName, subtitle, new Font("Segoe UI", 11F), Muted), 1);
        Wide(LabelFor(titleName + "PathLabel", pathCaption, new Font("Segoe UI", 10F, FontStyle.Bold), Text), 2);

        path.AccessibleName = pathCaption;
        path.BackColor = Field; path.ForeColor = Text; path.BorderStyle = BorderStyle.FixedSingle;
        path.Margin = new Padding(4,2,4,2); path.Font = new Font("Segoe UI", 11F);
        report.AccessibleName = reportCaption;
        report.BackColor = Field; report.ForeColor = Text; report.BorderStyle = BorderStyle.FixedSingle;
        report.Margin = new Padding(4,2,4,4); report.Font = new Font("Segoe UI", 11F);
        Wide(path, 3);
        foreach (var b in new[] { choose, primary, copy })
        {
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Border;
            b.BackColor = Secondary; b.ForeColor = Text;
            b.FlatAppearance.MouseOverBackColor = SecondaryHover;
            b.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
            b.RightToLeft = RightToLeft.Yes; b.TextAlign = ContentAlignment.MiddleCenter;
            b.MinimumSize = new Size(0, 40); b.Margin = new Padding(4, 6, 4, 6);
            b.Cursor = Cursors.Hand; b.UseVisualStyleBackColor = false;
        }
        primary.BackColor = Primary;
        primary.FlatAppearance.BorderColor = Accent;
        primary.FlatAppearance.MouseOverBackColor = PrimaryHover;
        card.Controls.Add(choose, 0, 4); card.Controls.Add(primary, 1, 4); card.Controls.Add(copy, 2, 4);
        Wide(LabelFor(titleName + "ReportLabel", reportCaption, new Font("Segoe UI", 10F, FontStyle.Bold), Text), 5);
        Wide(report, 6);
        return card;
    }
}
