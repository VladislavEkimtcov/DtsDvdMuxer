using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Text;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Renders DVD NTSC 16:9 (853x480 square-pixel) slide BMPs with baked-in track text
    /// matching AudioMuxer's CreateBMPImages, ResizeImage, DrawText, and ResolveRemainingTags pixel-for-pixel.
    /// </summary>
    public static class SlideRenderer
    {
        public const int NtscWidescreenWidth = 853;  // (int)Math.Round(Math.Floor(480.0 / 9.0 * 16.0))
        public const int NtscWidescreenHeight = 480;
        public const int SafeAreaPercent = 5;

        /// <summary>
        /// Exact port of AudioMuxer::ResolveRemainingTags(Object strWithTags).
        /// Text wrapped in %...% (such as %-% separator) is emitted only if non-empty text exists both before and after it.
        /// </summary>
        public static string ResolveRemainingTags(string strWithTags)
        {
            if (string.IsNullOrEmpty(strWithTags))
            {
                return string.Empty;
            }

            StringBuilder output = new StringBuilder();
            StringBuilder pending = new StringBuilder();
            bool insidePercent = false;
            bool seenOutput = false;

            for (int i = 0; i < strWithTags.Length; i++)
            {
                char ch = strWithTags[i];
                if (ch != '%')
                {
                    if (!insidePercent)
                    {
                        if (ch != ' ')
                        {
                            if (seenOutput)
                            {
                                output.Append(pending);
                            }
                            output.Append(ch);
                            pending.Length = 0;
                            seenOutput = true;
                        }
                        else
                        {
                            pending.Append(ch);
                        }
                    }
                    else
                    {
                        pending.Append(ch);
                    }
                }
                else
                {
                    insidePercent = !insidePercent;
                }
            }

            return output.ToString().Trim();
        }

        /// <summary>
        /// Exact port of AudioMuxer::CreateImageText for a track in an album.
        /// </summary>
        public static string CreateImageText(
            string artist,
            string album,
            string date,
            string genre,
            string comment,
            string title,
            string trackNumber,
            string template,
            IList<string> allTrackTitles,
            int trackIndex)
        {
            string tmpl = string.IsNullOrEmpty(template) ? PipelineRequest.DefaultTemplate : template;
            tmpl = tmpl.Replace("\r\n", "\n").Replace("\n", "\r\n");

            if (allTrackTitles != null && allTrackTitles.Count > 0)
            {
                if (tmpl.Contains("%titleprev"))
                {
                    for (int idx = trackIndex - 1; idx >= 0; idx--)
                    {
                        int delta = trackIndex - idx;
                        string token = "%titleprev" + delta.ToString("0#", CultureInfo.InvariantCulture) + "%";
                        tmpl = tmpl.Replace(token, allTrackTitles[idx] ?? string.Empty);
                    }
                }
                if (tmpl.Contains("%titlenext"))
                {
                    for (int idx = trackIndex + 1; idx < allTrackTitles.Count; idx++)
                    {
                        int delta = idx - trackIndex;
                        string token = "%titlenext" + delta.ToString("0#", CultureInfo.InvariantCulture) + "%";
                        tmpl = tmpl.Replace(token, allTrackTitles[idx] ?? string.Empty);
                    }
                }
            }

            tmpl = tmpl
                .Replace("%artist%", artist ?? string.Empty)
                .Replace("%album%", album ?? string.Empty)
                .Replace("%date%", date ?? string.Empty)
                .Replace("%genre%", genre ?? string.Empty)
                .Replace("%comment%", comment ?? string.Empty)
                .Replace("%tracknumber%", trackNumber ?? string.Empty)
                .Replace("%title%", title ?? string.Empty)
                .Replace("%cr%", "\r\n");

            string[] rawLines = tmpl.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            StringBuilder finalBuilder = new StringBuilder();
            for (int i = 0; i < rawLines.Length; i++)
            {
                string[] pipes = rawLines[i].Split('|');
                string resolvedMain = ResolveRemainingTags(pipes[0].Trim());
                if (i == 0)
                {
                    finalBuilder.Append(resolvedMain);
                }
                else
                {
                    finalBuilder.Append("\r\n").Append(resolvedMain);
                }
                for (int p = 1; p < pipes.Length; p++)
                {
                    finalBuilder.Append('|').Append(pipes[p]);
                }
            }
            return finalBuilder.ToString();
        }

        /// <summary>
        /// Renders the 853x480 BMP slide matching AudioMuxer DVD NTSC 16:9 defaults and saves it to outputBmpPath.
        /// </summary>
        public static void RenderSlideToBmp(string coverImagePath, string textToPrint, string outputBmpPath)
        {
            using (Bitmap bmp = RenderSlideBitmap(coverImagePath, textToPrint))
            {
                string dir = Path.GetDirectoryName(outputBmpPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                bmp.Save(outputBmpPath, ImageFormat.Bmp);
            }
        }

        /// <summary>
        /// Renders an in-memory 853x480 Format32bppArgb Bitmap identical to AudioMuxer CreateBMPImages defaults
        /// (#000000 background, Arial 36pt Bold, #FFFFFF fill, #808080 Shadow (+2,+2), Bottom Center, 5% safe area).
        /// </summary>
        public static Bitmap RenderSlideBitmap(string coverImagePath, string textToPrint)
        {
            int width = NtscWidescreenWidth;
            int height = NtscWidescreenHeight;
            int safeY = (int)Math.Round((SafeAreaPercent / 100.0) * height); // 24

            Color bgColor = Color.FromArgb(255, 0, 0, 0);        // #000000
            Color fillColor = Color.FromArgb(255, 255, 255, 255); // #FFFFFF
            Color outlineColor = Color.FromArgb(255, 128, 128, 128); // #808080

            Bitmap canvas = ResizeImageExact(coverImagePath, width, height, true, true, true, bgColor);

            using (SolidBrush defaultFillBrush = new SolidBrush(fillColor))
            using (SolidBrush outlineBrush = new SolidBrush(outlineColor))
            using (Font baseFont = new Font("Arial", 36f, FontStyle.Bold))
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; // 5
                g.SmoothingMode = SmoothingMode.HighQuality;              // 2
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;          // 2
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; // 7

                int iPointX = (int)Math.Round(Math.Floor(width / 2.0)); // 426 ("Center")
                int iPointY = height - safeY;                           // 456 ("Bottom")

                string normalized = (textToPrint ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "\r\n");
                string[] lines = normalized.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                int lastIdx = lines.Length - 1;

                // Trim trailing blank lines (CreateBMPImages IL_07A7-IL_07F5)
                if (lastIdx > 0)
                {
                    for (int idx = lastIdx; idx >= 0; idx--)
                    {
                        string[] parts = lines[idx].Split('|');
                        if (parts[0].Trim().Length == 0)
                        {
                            lastIdx--;
                        }
                        else
                        {
                            break;
                        }
                    }

                    // Shift out leading blank lines (CreateBMPImages IL_0808-IL_0860)
                    while (lastIdx > 0 && lines[0].Split('|')[0].Trim().Length == 0)
                    {
                        for (int k = 1; k <= lastIdx; k++)
                        {
                            lines[k - 1] = lines[k];
                        }
                        lastIdx--;
                    }
                }

                // Bottom-up line rendering (Orientation = "Bottom")
                for (int idx = lastIdx; idx >= 0; idx--)
                {
                    Brush lineBrush = defaultFillBrush;
                    bool ownsBrush = false;
                    string lineText;
                    int fontSize;
                    DeriveTemplateAttrib(lines[idx], out lineText, out fontSize, ref lineBrush, out ownsBrush, baseFont, 1.0f);

                    try
                    {
                        int textHeight;
                        int actualFontSize;
                        DrawTextExact(
                            lineText,
                            g,
                            out textHeight,
                            out actualFontSize,
                            iPointX,
                            iPointY,
                            outlineColor,
                            StringAlignment.Center, // vAlign = Center
                            StringAlignment.Far,    // hAlign (LineAlignment) = Far (Bottom)
                            baseFont,
                            true,
                            SafeAreaPercent,
                            width,
                            height,
                            outlineBrush,
                            "Shadow",
                            lineBrush,
                            fontSize);

                        // Intentional AudioMuxer CreateBMPImages parity:
                        // AudioMuxer decrements iPointY by TextFontSize (not TextHeight).
                        iPointY -= actualFontSize;
                    }
                    finally
                    {
                        if (ownsBrush && lineBrush != null)
                        {
                            lineBrush.Dispose();
                        }
                    }
                }
            }

            return canvas;
        }

        private static Bitmap ResizeImageExact(
            string srcImagePath,
            int tgtWidth,
            int tgtHeight,
            bool propResize,
            bool forMedia,
            bool xWidescreen,
            Color bgColor)
        {
            Bitmap canvas = new Bitmap(tgtWidth, tgtHeight, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            using (SolidBrush bgBrush = new SolidBrush(bgColor))
            using (SolidBrush clearBrush = new SolidBrush(Color.FromArgb(0, 0, 0, 0)))
            {
                g.FillRectangle(forMedia ? bgBrush : clearBrush, new Rectangle(0, 0, canvas.Width, canvas.Height));

                string firstToken = (srcImagePath ?? string.Empty)
                    .Split(new string[] { " | " }, StringSplitOptions.None)[0];

                if (string.IsNullOrEmpty(firstToken) ||
                    string.Equals(firstToken, "DEFAULT", StringComparison.Ordinal))
                {
                    g.FillRectangle(bgBrush, new Rectangle(0, 0, canvas.Width, canvas.Height));
                    return canvas;
                }

                if (!File.Exists(firstToken))
                {
                    return canvas;
                }

                using (Bitmap src = new Bitmap(firstToken))
                {
                    int resW;
                    int resH;
                    if (propResize)
                    {
                        double wScale = (double)tgtWidth / src.Width;
                        double hScale = (double)tgtHeight / src.Height;
                        double scale;
                        if (forMedia)
                        {
                            if (xWidescreen)
                            {
                                if (src.Width > src.Height)
                                {
                                    scale = wScale;
                                    if (scale * src.Height < tgtHeight)
                                    {
                                        scale = hScale;
                                    }
                                }
                                else
                                {
                                    scale = hScale;
                                }
                            }
                            else
                            {
                                scale = hScale;
                            }
                        }
                        else
                        {
                            scale = hScale < wScale ? hScale : wScale;
                        }

                        if (scale > 1.0) scale = 1.0;

                        resW = (int)Math.Round(scale * src.Width);
                        resH = (int)Math.Round(scale * src.Height);
                    }
                    else
                    {
                        resW = tgtWidth;
                        resH = tgtHeight;
                    }

                    using (Bitmap resized = new Bitmap(resW, resH, PixelFormat.Format32bppArgb))
                    using (Graphics rg = Graphics.FromImage(resized))
                    {
                        rg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                        rg.SmoothingMode = SmoothingMode.HighQuality;
                        rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        rg.DrawImage(
                            src,
                            new Rectangle(0, 0, resW, resH),
                            new Rectangle(0, 0, src.Width, src.Height),
                            GraphicsUnit.Pixel);

                        int dx = canvas.Width - resized.Width;
                        int dy = canvas.Height - resized.Height;
                        int offX = (int)Math.Round(Math.Abs(Math.Floor(dx / 2.0)));
                        int offY = (int)Math.Round(Math.Abs(Math.Floor(dy / 2.0)));

                        if (dx >= 0)
                        {
                            g.DrawImage(resized, new Point(offX, dy >= 0 ? offY : 0));
                        }
                        else if (dy >= 0)
                        {
                            g.DrawImage(resized, new Point(0, offY));
                        }
                        else
                        {
                            g.DrawImage(
                                resized,
                                new Rectangle(0, 0, canvas.Width, canvas.Height),
                                new Rectangle(offX, offY, canvas.Width + offX, canvas.Height + offY),
                                GraphicsUnit.Pixel);
                        }
                    }
                }
            }
            return canvas;
        }

        private static void DeriveTemplateAttrib(
            string strToParse,
            out string strToDraw,
            out int iFontSize,
            ref Brush lineFill,
            out bool ownsBrush,
            Font baseFont,
            float multFactor)
        {
            ownsBrush = false;
            string[] parts = (strToParse ?? string.Empty).Split('|');
            strToDraw = parts[0].Trim();
            iFontSize = (int)Math.Round(Math.Floor(baseFont.Size * multFactor));
            if (parts.Length > 1)
            {
                string pctStr = parts[1].Trim().Replace("%", "");
                double pct;
                if (double.TryParse(pctStr, NumberStyles.Float, CultureInfo.InvariantCulture, out pct))
                {
                    iFontSize = (int)Math.Round(Math.Floor(iFontSize * (pct / 100.0)));
                }
                if (parts.Length == 3 && !string.Equals(parts[2], "default", StringComparison.Ordinal))
                {
                    Color c = ParseHexColor(parts[2].Trim(), Color.White);
                    lineFill = new SolidBrush(c);
                    ownsBrush = true;
                }
            }
        }

        private static void DrawTextExact(
            string textToDraw,
            Graphics g,
            out int textHeight,
            out int textFontSize,
            int iPointX,
            int iPointY,
            Color xOutline,
            StringAlignment vAlign,
            StringAlignment hAlign,
            Font baseFont,
            bool fontAutoSize,
            int safeAreaPerc,
            int width,
            int height,
            Brush outlineAsBrush,
            string outlineType,
            Brush fillBrush,
            int iFontSize)
        {
            bool blankLine = false;
            Point ptNormal = new Point(iPointX, iPointY);
            Point ptShadow = new Point(iPointX + 2, iPointY + 2);

            using (StringFormat sf = new StringFormat())
            using (GraphicsPath gpNormal = new GraphicsPath())
            using (GraphicsPath gpShadow = new GraphicsPath())
            using (Pen penNormal = new Pen(xOutline, 1f))
            using (Pen penShadow = new Pen(outlineAsBrush, 1f))
            {
                penNormal.Alignment = PenAlignment.Inset;
                penShadow.Alignment = PenAlignment.Inset;
                sf.Alignment = vAlign;
                sf.LineAlignment = hAlign;

                string drawStr = textToDraw ?? string.Empty;
                if (string.Equals(drawStr, string.Empty, StringComparison.Ordinal))
                {
                    drawStr = "A";
                    blankLine = true;
                }

                gpNormal.AddString(drawStr, baseFont.FontFamily, (int)baseFont.Style, iFontSize, ptNormal, sf);
                gpShadow.AddString(drawStr, baseFont.FontFamily, (int)baseFont.Style, iFontSize, ptShadow, sf);

                int marginX = (int)Math.Round((safeAreaPerc / 100.0) * width);
                int maxWidth = width - marginX;
                double maxHeight = ((100 - safeAreaPerc) / 100.0) * height;

                while (fontAutoSize &&
                       (gpNormal.GetBounds().Width > maxWidth || gpNormal.GetBounds().Height > maxHeight) &&
                       iFontSize > 1)
                {
                    gpNormal.Reset();
                    gpShadow.Reset();
                    iFontSize--;
                    gpNormal.AddString(drawStr, baseFont.FontFamily, (int)baseFont.Style, iFontSize, ptNormal, sf);
                    gpShadow.AddString(drawStr, baseFont.FontFamily, (int)baseFont.Style, iFontSize, ptShadow, sf);
                }

                textHeight = (int)Math.Round(gpNormal.GetBounds().Height);
                textFontSize = iFontSize;

                if (!blankLine)
                {
                    if (string.Equals(outlineType, "Outline", StringComparison.Ordinal))
                    {
                        g.FillPath(fillBrush, gpNormal);
                        g.DrawPath(penNormal, gpNormal);
                    }
                    else if (string.Equals(outlineType, "Shadow", StringComparison.Ordinal))
                    {
                        g.FillPath(outlineAsBrush, gpShadow);
                        g.FillPath(fillBrush, gpNormal);
                    }
                    else if (string.Equals(outlineType, "Subtitle", StringComparison.Ordinal))
                    {
                        g.FillPath(outlineAsBrush, gpShadow);
                        g.DrawPath(penShadow, gpShadow);
                        g.FillPath(fillBrush, gpNormal);
                        g.DrawPath(penNormal, gpNormal);
                    }
                    else
                    {
                        g.FillPath(fillBrush, gpNormal);
                    }
                }
            }
        }

        private static Color ParseHexColor(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            string s = hex.Trim().TrimStart('#');
            if (s.Length == 6)
            {
                int r;
                int g;
                int b;
                if (int.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
                    int.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
                    int.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                {
                    return Color.FromArgb(255, r, g, b);
                }
            }
            return fallback;
        }
    }
}
