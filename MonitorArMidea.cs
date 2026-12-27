using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyVersion("1.2.1.0")]
[assembly: AssemblyFileVersion("1.2.1.0")]

class HaSettings
{
    public string Url = "";
    public string Token = "";
    public string[] RoomOrder = new string[0];
}

sealed class AirflowSelector
{
    public string EntityId;
    public string Position;
    public string[] Options;
    public bool Available { get { return Position != "unavailable"; } }
}

class ClimateEntity
{
    public string EntityId = "";
    public string FriendlyName = "";
    public string ShortName = "";
    public string State = "off";
    public double? CurrentTemp;
    public double TargetTemp = 24;
    public double MinTemp = 16;
    public double MaxTemp = 30;
    public double TempStep = 1.0;
    public string[] HvacModes = new[] { "off", "cool", "auto", "dry", "heat", "fan_only" };
    public string FanMode = "auto";
    public string[] FanModes = new[] { "auto", "silent", "low", "medium", "high", "full" };
    public string SwingMode = "off";
    public string[] SwingModes = new[] { "off", "vertical", "horizontal", "both" };
    public string PresetMode = "none";
    public string[] PresetModes = new[] { "none", "eco", "boost", "sleep", "comfort", "away" };
    public double? PowerWatts;
    public double? CurrentEnergyKwh;
    public double? TotalEnergyKwh;

    public AirflowSelector VerticalAirflow;
    public AirflowSelector HorizontalAirflow;

    public bool IsOn { get { return State != "off" && State != "unavailable" && State != "unknown"; } }
}

static class AirflowPosition
{
    public static readonly string[] Vertical = { "up", "up_mid", "middle", "down_mid", "down" };

    public static string Label(string position)
    {
        switch (position)
        {
            case "up": return "1 · Topo";
            case "up_mid": return "2 · Alto";
            case "middle": return "3 · Centro";
            case "down_mid": return "4 · Baixo";
            case "down": return "5 · Base";
            case "left": return "Esquerda";
            case "left_mid": return "Entre esquerda e centro";
            case "right_mid": return "Entre centro e direita";
            case "right": return "Direita";
            case "off": return "Sem ajuste";
            case "unavailable": return "Indisponível";
            case "unknown": return "Sem leitura";
            default: return position;
        }
    }
}

static class UiHelper
{
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0.1f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Color ModeColor(string state)
    {
        switch ((state ?? "").ToLowerInvariant())
        {
            case "cool": return Color.FromArgb(14, 165, 233);
            case "heat": return Color.FromArgb(249, 115, 22);
            case "dry": return Color.FromArgb(20, 184, 166);
            case "fan_only": return Color.FromArgb(99, 102, 241);
            case "auto": return Color.FromArgb(16, 185, 129);
            default: return Color.FromArgb(148, 163, 184);
        }
    }

    public static string ModeLabel(string mode)
    {
        switch ((mode ?? "").ToLowerInvariant())
        {
            case "off": return "Desligado";
            case "cool": return "Resfriar";
            case "heat": return "Aquecer";
            case "dry": return "Desumid.";
            case "fan_only": return "Ventilar";
            case "auto": return "Auto";
            default: return mode ?? "—";
        }
    }

    public static string FanLabel(string mode)
    {
        switch ((mode ?? "").ToLowerInvariant())
        {
            case "auto": return "Auto";
            case "silent": return "Silenc.";
            case "low": return "Baixa";
            case "medium": return "Média";
            case "high": return "Alta";
            case "full": return "Turbo";
            default: return mode ?? "—";
        }
    }

    public static string SwingLabel(string mode)
    {
        switch ((mode ?? "").ToLowerInvariant())
        {
            case "off": return "Desligada";
            case "vertical": return "Vertical";
            case "horizontal": return "Horizontal";
            case "both": return "Ambas";
            default: return mode ?? "—";
        }
    }

    public static string PresetLabel(string mode)
    {
        switch ((mode ?? "").ToLowerInvariant())
        {
            case "none": return "Normal";
            case "eco": return "Eco";
            case "boost": return "Turbo (Boost)";
            case "sleep": return "Dormir (Sleep)";
            case "comfort": return "Conforto";
            case "away": return "Ausente";
            default: return mode ?? "—";
        }
    }

    public static string ShortRoomName(string name)
    {
        if (String.IsNullOrWhiteSpace(name)) return "Ar";
        string n = name.Trim();
        if (n.StartsWith("Ar-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(3).Trim();
        if (n.StartsWith("Ar ", StringComparison.OrdinalIgnoreCase)) n = n.Substring(3).Trim();
        if (n.IndexOf("Sala", StringComparison.OrdinalIgnoreCase) >= 0) return "Sala";
        if (n.Length > 12) return n.Substring(0, 12);
        return n;
    }

    public static void DrawSnowflake(Graphics g, RectangleF rect, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = rect.X + rect.Width / 2f;
        float cy = rect.Y + rect.Height / 2f;
        float r = Math.Min(rect.Width, rect.Height) * 0.44f;
        using (var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            for (int i = 0; i < 6; i++)
            {
                double a = i * Math.PI / 3.0;
                float x2 = cx + (float)(Math.Cos(a) * r);
                float y2 = cy + (float)(Math.Sin(a) * r);
                g.DrawLine(pen, cx, cy, x2, y2);
                float bx = cx + (float)(Math.Cos(a) * r * 0.62f);
                float by = cy + (float)(Math.Sin(a) * r * 0.62f);
                float br = r * 0.28f;
                g.DrawLine(pen, bx, by, bx + (float)(Math.Cos(a + 0.7) * br), by + (float)(Math.Sin(a + 0.7) * br));
                g.DrawLine(pen, bx, by, bx + (float)(Math.Cos(a - 0.7) * br), by + (float)(Math.Sin(a - 0.7) * br));
            }
        }
    }
}

static class HaClient
{
    static readonly HttpClient Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 16 * 1024 * 1024
    };

    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static async Task<List<ClimateEntity>> GetClimates(HaSettings s)
    {
        using (var req = new HttpRequestMessage(HttpMethod.Get, s.Url.TrimEnd('/') + "/api/states"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
            using (var resp = await Client.SendAsync(req).ConfigureAwait(false))
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                    throw new InvalidOperationException("Acesso negado pelo Home Assistant. Confira o token.");
                resp.EnsureSuccessStatusCode();
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                var list = js.Deserialize<object[]>(body);
                var result = new List<ClimateEntity>();
                if (list == null) return result;
                var sensorValues = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                var selectors = new Dictionary<string, AirflowSelector>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in list)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    string sid = GetStr(d, "entity_id");
                    if (sid == null) continue;
                    var sattrs = d.ContainsKey("attributes") ? d["attributes"] as Dictionary<string, object> : null;
                    if (sid.StartsWith("select.", StringComparison.OrdinalIgnoreCase))
                    {
                        selectors[sid] = new AirflowSelector
                        {
                            EntityId = sid,
                            Position = GetStr(d, "state") ?? "unknown",
                            Options = GetStrArray(sattrs, "options") ?? new string[0]
                        };
                    }
                    if (!sid.StartsWith("sensor.", StringComparison.OrdinalIgnoreCase)) continue;
                    double sv;
                    string sstate = GetStr(d, "state");
                    if (sstate != null && Double.TryParse(sstate, NumberStyles.Float, CultureInfo.InvariantCulture, out sv) && !Double.IsNaN(sv) && !Double.IsInfinity(sv))
                    {
                        string unit = GetStr(sattrs, "unit_of_measurement");
                        if (unit == "kW") sv *= 1000.0;
                        sensorValues[sid] = sv;
                    }
                }
                foreach (var item in list)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    string id = GetStr(d, "entity_id");
                    if (id == null || !id.StartsWith("climate.", StringComparison.OrdinalIgnoreCase)) continue;
                    var attrs = d.ContainsKey("attributes") ? d["attributes"] as Dictionary<string, object> : null;
                    string fname = GetStr(attrs, "friendly_name") ?? id;
                    string slug = id.Substring("climate.".Length);
                    double? realtimeW = FirstSensor(
                        sensorValues,
                        "sensor." + slug + "_potencia_em_tempo_real",
                        "sensor." + slug + "_realtime_power");
                    double? compressorW = FirstSensor(
                        sensorValues,
                        "sensor." + slug + "_potencia_do_compressor",
                        "sensor." + slug + "_compressor_power");
                    var c = new ClimateEntity
                    {
                        EntityId = id,
                        FriendlyName = fname,
                        ShortName = UiHelper.ShortRoomName(fname),
                        State = GetStr(d, "state") ?? "off",
                        CurrentTemp = GetDbl(attrs, "current_temperature"),
                        TargetTemp = GetDbl(attrs, "temperature") ?? 24.0,
                        MinTemp = GetDbl(attrs, "min_temp") ?? 16.0,
                        MaxTemp = GetDbl(attrs, "max_temp") ?? 30.0,
                        TempStep = GetDbl(attrs, "target_temp_step") ?? 1.0,
                        FanMode = GetStr(attrs, "fan_mode") ?? "auto",
                        SwingMode = GetStr(attrs, "swing_mode") ?? "off",
                        PresetMode = GetStr(attrs, "preset_mode") ?? "none",
                        HvacModes = GetStrArray(attrs, "hvac_modes") ?? new[] { "off", "cool", "auto", "dry", "heat", "fan_only" },
                        FanModes = GetStrArray(attrs, "fan_modes") ?? new[] { "auto", "silent", "low", "medium", "high", "full" },
                        SwingModes = GetStrArray(attrs, "swing_modes") ?? new[] { "off", "vertical", "horizontal", "both" },
                        PresetModes = GetStrArray(attrs, "preset_modes") ?? new[] { "none", "eco", "boost", "sleep", "comfort", "away" },
                        PowerWatts = ResolvePowerWatts(realtimeW, compressorW),
                        CurrentEnergyKwh = FirstSensor(
                            sensorValues,
                            "sensor." + slug + "_consumo_atual_de_energia",
                            "sensor." + slug + "_current_energy_consumption"),
                        TotalEnergyKwh = FirstSensor(
                            sensorValues,
                            "sensor." + slug + "_consumo_total_de_energia",
                            "sensor." + slug + "_total_energy_consumption")
                    };
                    selectors.TryGetValue("select." + slug + "_airflow_vertical", out c.VerticalAirflow);
                    selectors.TryGetValue("select." + slug + "_airflow_horizontal", out c.HorizontalAirflow);
                    if (c.TempStep <= 0 || c.TempStep > 2) c.TempStep = 1.0;
                    result.Add(c);
                }
                result.Sort((a, b) => String.Compare(a.ShortName, b.ShortName, StringComparison.CurrentCultureIgnoreCase));
                return result;
            }
        }
    }

    public static async Task CallService(HaSettings s, string service, Dictionary<string, object> payload, string domain = "climate")
    {
        var js = new JavaScriptSerializer();
        string json = js.Serialize(payload);
        using (var req = new HttpRequestMessage(HttpMethod.Post, s.Url.TrimEnd('/') + "/api/services/" + domain + "/" + service))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using (var resp = await Client.SendAsync(req).ConfigureAwait(false))
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                    throw new InvalidOperationException("Acesso negado pelo Home Assistant.");
                resp.EnsureSuccessStatusCode();
            }
        }
    }

    static string GetStr(Dictionary<string, object> d, string k)
    {
        if (d == null || !d.ContainsKey(k) || d[k] == null) return null;
        return Convert.ToString(d[k], CultureInfo.InvariantCulture);
    }

    static double? GetDbl(Dictionary<string, object> d, string k)
    {
        if (d == null || !d.ContainsKey(k) || d[k] == null) return null;
        double v;
        if (Double.TryParse(Convert.ToString(d[k], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            return v;
        return null;
    }

    static string[] GetStrArray(Dictionary<string, object> d, string k)
    {
        if (d == null || !d.ContainsKey(k) || d[k] == null) return null;
        var arr = d[k] as System.Collections.IList;
        if (arr == null) return null;
        return arr.Cast<object>().Where(x => x != null).Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToArray();
    }

    static double? FirstSensor(Dictionary<string, double> sensors, params string[] keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            double val;
            if (sensors.TryGetValue(keys[i], out val)) return val;
        }
        return null;
    }

    static double? ResolvePowerWatts(double? realtimeW, double? compressorW)
    {
        if (!compressorW.HasValue) return realtimeW;
        if (!realtimeW.HasValue) return compressorW;
        // Models missing from midea-local's AC_EXCEPTIONS (e.g. 00000Q1A/00000Q1D)
        // decode C1/0x44 realtime_power as BCD instead of binary (~25-40% of real W).
        // C1/0x47 compressor_power is a plain binary integer in W. Total power cannot
        // be below compressor power, so Math.Max fixes affected units now and uses full
        // realtime_power automatically if Home Assistant fixes decoding later.
        return Math.Max(realtimeW.Value, compressorW.Value);
    }
}

sealed class RoomSelectorStrip : Panel
{
    public RoomSelectorStrip() { DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = UiHelper.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), 14))
        using (var fill = new SolidBrush(Color.FromArgb(232, 237, 244)))
            e.Graphics.FillPath(fill, path);
    }
}

sealed class RoomTabButton : Control
{
    bool hovered;
    public string RoomName = "Ar";
    public string SubText = "—";
    public bool IsActive;
    public Color StatusDot = Color.FromArgb(148, 163, 184);

    public RoomTabButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
    }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (IsActive || hovered)
        {
            if (IsActive)
            {
                using (var shadow = UiHelper.RoundedRect(new RectangleF(2, 3, Width - 4, Height - 4), 10))
                using (var fill = new SolidBrush(Color.FromArgb(22, 45, 65, 95))) g.FillPath(fill, shadow);
            }
            using (var shape = UiHelper.RoundedRect(new RectangleF(1, 1, Width - 3, Height - 4), 10))
            {
                using (var fill = new SolidBrush(IsActive ? Color.White : Color.FromArgb(242, 245, 249))) g.FillPath(fill, shape);
                if (IsActive) using (var pen = new Pen(Color.FromArgb(110, StatusDot), 1.2f)) g.DrawPath(pen, shape);
            }
        }
        using (var dotBrush = new SolidBrush(StatusDot))
            g.FillEllipse(dotBrush, 11, 13, 9, 9);
        using (var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
        using (var subFont = new Font("Segoe UI", 8.2f, FontStyle.Regular))
        {
            TextRenderer.DrawText(g, RoomName, titleFont, new Rectangle(24, 6, Width - 28, 22),
                IsActive ? Color.FromArgb(24, 35, 52) : Color.FromArgb(71, 85, 105),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, SubText, subFont, new Rectangle(24, 27, Width - 28, 18),
                Color.FromArgb(100, 116, 139),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }
}

sealed class PillButton : Control
{
    bool hovered;
    public string Caption = "";
    public string TagValue = "";
    public bool Selected;
    public Color Accent = Color.FromArgb(14, 165, 233);

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
    }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = UiHelper.RoundedRect(rect, 9))
        {
            Color bg = Selected ? Accent : (hovered ? Color.FromArgb(233, 240, 250) : Color.White);
            Color border = Selected ? Accent : Color.FromArgb(209, 219, 232);
            using (var fill = new SolidBrush(bg)) g.FillPath(fill, path);
            using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);
        }
        Color fg = Selected ? Color.White : Color.FromArgb(30, 41, 59);
        using (var font = new Font("Segoe UI", 9f, Selected ? FontStyle.Bold : FontStyle.Regular))
            TextRenderer.DrawText(g, Caption, font, new Rectangle(0, 0, Width, Height), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

sealed class TempProgressBar : Control
{
    public double Value = 24;
    public double Min = 16;
    public double Max = 30;
    public Color FillColor = Color.FromArgb(125, 211, 252);
    public Color BorderColor = Color.FromArgb(14, 165, 233);
    public event Action<double> ValueClicked;

    public TempProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Width <= 4) return;
        double ratio = Math.Max(0.0, Math.Min(1.0, (double)e.X / Width));
        double target = Math.Round(Min + ratio * (Max - Min));
        if (ValueClicked != null) ValueClicked(target);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Math.Max(8f, Height - 4f);
        float y = (Height - h) / 2f;
        float r = h / 2f;
        var track = new RectangleF(0.5f, y, Width - 1.5f, h);
        using (var path = UiHelper.RoundedRect(track, r))
        {
            using (var bg = new SolidBrush(Color.FromArgb(229, 234, 242))) g.FillPath(bg, path);
            using (var pen = new Pen(Color.FromArgb(203, 213, 225), 1f)) g.DrawPath(pen, path);
        }
        double pct = Max > Min ? Math.Max(0.0, Math.Min(1.0, (Value - Min) / (Max - Min))) : 0;
        float fillW = Math.Max(h, (float)((Width - 1.5f) * pct));
        using (var path = UiHelper.RoundedRect(new RectangleF(0.5f, y, fillW, h), r))
        {
            using (var bg = new SolidBrush(FillColor)) g.FillPath(bg, path);
            using (var pen = new Pen(BorderColor, 1.1f)) g.DrawPath(pen, path);
        }
    }
}

sealed class TaskbarAcSegment : Control
{
    bool hovered;
    public string DisplayText = "Ar · Carregando";
    public Color IconColor = Color.FromArgb(148, 163, 184);

    public TaskbarAcSegment()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
        TabStop = true;
    }
    public int MeasurePreferredWidth()
    {
        string text = (DisplayText ?? "Ar").Replace(" ", "\u2002");
        using (var bmp = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(bmp))
        using (var fmt = (StringFormat)StringFormat.GenericTypographic.Clone())
        {
            fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            var sz = g.MeasureString(text, Font, PointF.Empty, fmt);
            return Math.Max(110, 32 + (int)Math.Ceiling(sz.Width) + 12);
        }
    }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if (hovered)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = UiHelper.RoundedRect(new RectangleF(1, 2, Width - 3, Height - 5), 8))
            using (var fill = new SolidBrush(BackColor.GetBrightness() > 0.5f ? Color.FromArgb(24, 0, 0, 0) : Color.FromArgb(36, 255, 255, 255)))
                e.Graphics.FillPath(fill, shape);
        }
        UiHelper.DrawSnowflake(e.Graphics, new RectangleF(6, (Height - 20) / 2f, 20, 20), IconColor);
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (var brush = new SolidBrush(ForeColor))
        using (var fmt = (StringFormat)StringFormat.GenericTypographic.Clone())
        {
            fmt.Alignment = StringAlignment.Near;
            fmt.LineAlignment = StringAlignment.Center;
            fmt.FormatFlags |= StringFormatFlags.NoWrap;
            string text = (DisplayText ?? "Ar").Replace(" ", "\u2002");
            e.Graphics.DrawString(text, Font, brush, new RectangleF(31, 0, Width - 34, Height), fmt);
        }
    }
}

sealed class TaskbarAcForm : Form
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    const uint GW_HWNDPREV = 3;
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20;
    const int WS_EX_TOOLWINDOW = 0x80;
    const int DWMWA_CLOAKED = 14;
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    public readonly TaskbarAcSegment Segment = new TaskbarAcSegment { Dock = DockStyle.Fill };

    public TaskbarAcForm()
    {
        Text = "Monitor Ar Midea Taskbar";
        ShowInTaskbar = false;
        TopMost = true;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(28, 28, 28);
        ForeColor = Color.FromArgb(245, 245, 245);
        Font = new Font("Segoe UI Variable Text", 10.5f, FontStyle.Regular);
        Segment.Font = Font;
        Segment.ForeColor = ForeColor;
        ClientSize = new Size(155, 36);
        Controls.Add(Segment);
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; }
    }

    bool IsIgnoredWindow(IntPtr w, IntPtr bar, bool ignoreToolWindow)
    {
        if (w == IntPtr.Zero || w == Handle || w == bar) return true;
        if (!IsWindowVisible(w) || IsIconic(w)) return true;
        int cloaked = 0;
        if (DwmGetWindowAttribute(w, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
        int ex = GetWindowLong(w, GWL_EXSTYLE);
        if ((ex & WS_EX_TRANSPARENT) != 0) return true;
        if (ignoreToolWindow && (ex & WS_EX_TOOLWINDOW) != 0) return true;
        var clsBuf = new StringBuilder(64);
        GetClassName(w, clsBuf, clsBuf.Capacity);
        string cls = clsBuf.ToString();
        if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
            cls == "EdgeUiInputTopWndClass" || cls == "DummyDwmListenerWindow" || cls == "tooltips_class32")
            return true;
        var txtBuf = new StringBuilder(64);
        GetWindowText(w, txtBuf, txtBuf.Capacity);
        string title = txtBuf.ToString();
        if (title == "Monitor Solar Taskbar" || title == "Monitor Ar Midea Taskbar") return true;
        return false;
    }

    bool IsTaskbarCovered(IntPtr bar, Rectangle target, Rectangle screen)
    {
        for (IntPtr w = GetWindow(bar, GW_HWNDPREV); w != IntPtr.Zero; w = GetWindow(w, GW_HWNDPREV))
        {
            if (IsIgnoredWindow(w, bar, false)) continue;
            Rect r;
            if (!GetWindowRect(w, out r)) continue;
            var wr = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            if (wr.Width < 20 || wr.Height < 20) continue;
            if (wr.IntersectsWith(target)) return true;
        }
        bool covered = false;
        EnumWindows((w, l) =>
        {
            if (IsIgnoredWindow(w, bar, true)) return true;
            Rect r;
            if (!GetWindowRect(w, out r)) return true;
            if (r.Left <= screen.Left + 2 && r.Top <= screen.Top + 2 &&
                r.Right >= screen.Right - 2 && r.Bottom >= screen.Bottom - 2)
            {
                covered = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return covered;
    }

    IntPtr GetInsertAfterHandle(IntPtr bar)
    {
        for (IntPtr w = GetWindow(bar, GW_HWNDPREV); w != IntPtr.Zero; w = GetWindow(w, GW_HWNDPREV))
        {
            if (w == Handle) continue;
            var txtBuf = new StringBuilder(64);
            GetWindowText(w, txtBuf, txtBuf.Capacity);
            string title = txtBuf.ToString();
            if (title == "Monitor Solar Taskbar" || title == "Monitor Ar Midea Taskbar") continue;
            return w;
        }
        return new IntPtr(-1);
    }

    public bool PositionOnTaskbar()
    {
        IntPtr bar = FindWindow("Shell_SecondaryTrayWnd", null);
        if (bar == IntPtr.Zero || !IsWindowVisible(bar)) bar = FindWindow("Shell_TrayWnd", null);
        Rect b;
        if (bar == IntPtr.Zero || !IsWindowVisible(bar) || !GetWindowRect(bar, out b)) { Hide(); return false; }
        var screen = Screen.FromHandle(bar).Bounds;
        int h = b.Bottom - b.Top;
        int w = Segment.MeasurePreferredWidth();
        if (h < 20 || h > 120 || b.Top >= screen.Bottom - 3 || (b.Right - b.Left) < w + 20) { Hide(); return false; }

        int x;
        IntPtr solarWnd = FindWindow(null, "Monitor Solar Taskbar");
        Rect sr;
        if (solarWnd != IntPtr.Zero && GetWindowRect(solarWnd, out sr) &&
            sr.Right > sr.Left && sr.Left >= b.Left && sr.Right <= b.Right)
        {
            x = sr.Right + 20;
        }
        else
        {
            x = b.Left + 220;
        }
        x = Math.Max(b.Left + 12, Math.Min(x, b.Right - w - 12));
        int y = b.Top + (h - 36) / 2;
        var bounds = new Rectangle(x, y, w, 36);

        if (IsTaskbarCovered(bar, bounds, screen))
        {
            if (Visible) Hide();
            return true;
        }

        try
        {
            using (var pixel = new Bitmap(1, 1))
            {
                using (var g = Graphics.FromImage(pixel)) g.CopyFromScreen(x, b.Top + 1, 0, 0, new Size(1, 1));
                var sampled = pixel.GetPixel(0, 0);
                if (BackColor != sampled) BackColor = sampled;
            }
        }
        catch { BackColor = Color.FromArgb(28, 28, 28); }

        if (Bounds != bounds) Bounds = bounds;
        if (!Visible) Show();
        SetWindowPos(Handle, new IntPtr(-1), x, y, w, 36, 0x10 | 0x40);
        Segment.Invalidate();
        return true;
    }
}

sealed class MideaMonitorApp : ApplicationContext
{
    const int PanelWidth = 456;
    const int PanelHeight = 684;
    static readonly string ProfileDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonitorArMidea");
    static readonly string ConfigPath = Path.Combine(ProfileDir, "settings.dat");
    static readonly string SolarConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonitorSolar", "settings.dat");

    readonly TaskbarAcForm taskbar = new TaskbarAcForm();
    readonly NotifyIcon tray = new NotifyIcon { Text = "Monitor Ar Midea" };
    readonly ToolTip tip = new ToolTip();
    readonly System.Windows.Forms.Timer posTimer = new System.Windows.Forms.Timer { Interval = 250 };
    readonly System.Windows.Forms.Timer refreshTimer = new System.Windows.Forms.Timer { Interval = 10000 };
    readonly System.Windows.Forms.Timer tempDebounce = new System.Windows.Forms.Timer { Interval = 350 };

    HaSettings settings = new HaSettings();
    List<ClimateEntity> climates = new List<ClimateEntity>();
    string activeEntityId = "";
    bool busy, closed, suppressEvents, airflowBusy;
    double? pendingTemp;
    string pendingTempEntity;
    string lastError = "";

    // Panel UI controls
    readonly Form panel;
    readonly RoomSelectorStrip roomStrip;
    readonly List<RoomTabButton> roomTabs = new List<RoomTabButton>();
    readonly Label roomTitle;
    readonly Label ambientLabel;
    readonly Label powerLabel;
    readonly PillButton powerBtn;
    readonly Label targetTempLabel;
    readonly PillButton minusBtn;
    readonly PillButton plusBtn;
    readonly TempProgressBar tempBar;
    readonly Label tempRangeLabel;
    readonly FlowLayoutPanel hvacFlow;
    readonly FlowLayoutPanel fanFlow;
    readonly ComboBox swingCombo;
    readonly ComboBox presetCombo;
    readonly Button[] verticalButtons = new Button[5];
    readonly Button verticalOffButton;
    readonly ComboBox horizontalCombo;
    readonly CheckBox allAirflow;
    readonly Label airflowState;
    string[] horizontalOptions = new string[0];
    readonly Label statusLabel;
    readonly ContextMenuStrip menu;

    public MideaMonitorApp()
    {
        LoadSettings();

        // Tray icon (snowflake bitmap)
        using (var bmp = new Bitmap(32, 32))
        {
            using (var g = Graphics.FromImage(bmp)) UiHelper.DrawSnowflake(g, new RectangleF(2, 2, 28, 28), Color.FromArgb(56, 189, 248));
            IntPtr hIcon = bmp.GetHicon();
            tray.Icon = (Icon)Icon.FromHandle(hIcon).Clone();
            DestroyIcon(hIcon);
        }

        // Build Control Panel (matching CodexTokenMonitor style)
        panel = new Form
        {
            Text = "Controle de Ar-Condicionado · Midea",
            ClientSize = new Size(PanelWidth, PanelHeight),
            AutoScroll = true,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = true,
            TopMost = false,
            BackColor = Color.FromArgb(247, 249, 252),
            ForeColor = Color.FromArgb(27, 39, 57),
            Font = new Font("Segoe UI", 10),
            FormBorderStyle = FormBorderStyle.FixedSingle,
            MaximizeBox = false,
            Icon = tray.Icon
        };
        panel.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; panel.Hide(); } };

        roomStrip = new RoomSelectorStrip { Bounds = new Rectangle(16, 14, 424, 58), BackColor = panel.BackColor };
        panel.Controls.Add(roomStrip);

        roomTitle = new Label
        {
            Text = "AR-CONDICIONADO",
            Bounds = new Rectangle(18, 82, 290, 26),
            Font = new Font("Segoe UI", 13, FontStyle.Bold)
        };
        panel.Controls.Add(roomTitle);

        ambientLabel = new Label
        {
            Text = "Ambiente: —",
            Bounds = new Rectangle(18, 110, 290, 20),
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Segoe UI", 9.5f)
        };
        panel.Controls.Add(ambientLabel);

        powerLabel = new Label
        {
            Text = "Consumo: —",
            Bounds = new Rectangle(18, 132, 422, 20),
            ForeColor = Color.FromArgb(14, 116, 144),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        panel.Controls.Add(powerLabel);

        powerBtn = new PillButton
        {
            Caption = "Ligar",
            Bounds = new Rectangle(322, 86, 116, 38),
            Accent = Color.FromArgb(16, 185, 129)
        };
        powerBtn.Click += (s, e) => ToggleActivePower();
        panel.Controls.Add(powerBtn);

        // Temperature card
        var tempCard = new Panel
        {
            Bounds = new Rectangle(16, 162, 424, 108),
            BackColor = Color.White
        };
        tempCard.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.FromArgb(221, 229, 240), 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, tempCard.Width - 1, tempCard.Height - 1);
        };
        panel.Controls.Add(tempCard);

        minusBtn = new PillButton { Caption = "−", Bounds = new Rectangle(18, 14, 54, 44), Accent = Color.FromArgb(14, 165, 233) };
        minusBtn.Click += (s, e) => NudgeTemp(-1);
        tempCard.Controls.Add(minusBtn);

        targetTempLabel = new Label
        {
            Text = "24 °C",
            Bounds = new Rectangle(82, 10, 260, 48),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 24, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42)
        };
        tempCard.Controls.Add(targetTempLabel);

        plusBtn = new PillButton { Caption = "+", Bounds = new Rectangle(352, 14, 54, 44), Accent = Color.FromArgb(14, 165, 233) };
        plusBtn.Click += (s, e) => NudgeTemp(1);
        tempCard.Controls.Add(plusBtn);

        tempBar = new TempProgressBar { Bounds = new Rectangle(18, 68, 388, 14) };
        tempBar.ValueClicked += v => SetTargetTemp(v);
        tempCard.Controls.Add(tempBar);

        tempRangeLabel = new Label
        {
            Text = "16 °C                                                                               30 °C",
            Bounds = new Rectangle(18, 84, 388, 18),
            Font = new Font("Segoe UI", 8.2f),
            ForeColor = Color.FromArgb(120, 134, 152)
        };
        tempCard.Controls.Add(tempRangeLabel);

        // HVAC Mode section
        panel.Controls.Add(new Label { Text = "Modo de operação", Bounds = new Rectangle(18, 280, 200, 20), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        hvacFlow = new FlowLayoutPanel { Bounds = new Rectangle(16, 303, 424, 40), WrapContents = false, BackColor = Color.Transparent };
        panel.Controls.Add(hvacFlow);

        // Fan Mode section
        panel.Controls.Add(new Label { Text = "Velocidade da ventilação", Bounds = new Rectangle(18, 348, 220, 20), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        fanFlow = new FlowLayoutPanel { Bounds = new Rectangle(16, 371, 424, 40), WrapContents = false, BackColor = Color.Transparent };
        panel.Controls.Add(fanFlow);

        // Swing & Preset row
        panel.Controls.Add(new Label { Text = "Oscilação (Swing)", Bounds = new Rectangle(18, 418, 195, 20), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        swingCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(18, 440, 200, 28) };
        swingCombo.SelectedIndexChanged += (s, e) => { if (!suppressEvents) ApplySwing(); };
        panel.Controls.Add(swingCombo);

        panel.Controls.Add(new Label { Text = "Função especial", Bounds = new Rectangle(236, 418, 200, 20), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        presetCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(236, 440, 204, 28) };
        presetCombo.SelectedIndexChanged += (s, e) => { if (!suppressEvents) ApplyPreset(); };
        panel.Controls.Add(presetCombo);

        panel.Controls.Add(new Label { Text = "Posição vertical da aleta", Bounds = new Rectangle(18, 471, 220, 20), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        allAirflow = new CheckBox { Text = "Posições em todos os ligados", Bounds = new Rectangle(238, 468, 202, 24), Font = new Font("Segoe UI", 8.5f) };
        allAirflow.CheckedChanged += (s, e) => RenderAirflow(ActiveClimate);
        panel.Controls.Add(allAirflow);
        for (int i = 0; i < verticalButtons.Length; i++)
        {
            string position = AirflowPosition.Vertical[i];
            var button = new Button
            {
                Text = AirflowPosition.Label(position),
                AccessibleName = "Posição vertical " + AirflowPosition.Label(position),
                Bounds = new Rectangle(18 + i * 85, 494, 81, 30),
                Enabled = false,
                UseVisualStyleBackColor = false
            };
            button.Click += (s, e) => ApplyAirflow(true, position);
            verticalButtons[i] = button;
            panel.Controls.Add(button);
        }

        verticalOffButton = new Button { Text = "Sem ajuste vertical", Bounds = new Rectangle(18, 530, 202, 28), Enabled = false, UseVisualStyleBackColor = false };
        verticalOffButton.Click += (s, e) => ApplyAirflow(true, "off");
        panel.Controls.Add(verticalOffButton);
        panel.Controls.Add(new Label { Text = "Horizontal", Bounds = new Rectangle(232, 534, 74, 20), Font = new Font("Segoe UI", 9f) });
        horizontalCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(310, 531, 130, 28), Enabled = false };
        horizontalCombo.SelectionChangeCommitted += (s, e) =>
        {
            int index = horizontalCombo.SelectedIndex;
            if (index >= 0 && index < horizontalOptions.Length) ApplyAirflow(false, horizontalOptions[index]);
        };
        panel.Controls.Add(horizontalCombo);
        airflowState = new Label { Bounds = new Rectangle(18, 562, 422, 39), Font = new Font("Segoe UI", 8.5f) };
        panel.Controls.Add(airflowState);

        statusLabel = new Label
        {
            Text = "Conectando ao Home Assistant...",
            Bounds = new Rectangle(18, 604, 420, 24),
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = Color.FromArgb(100, 116, 139)
        };
        panel.Controls.Add(statusLabel);

        // Bottom buttons
        AddActionButton("Desligar todos", 16, 634, 122, (s, e) => TurnOffAll());
        AddActionButton("Atualizar", 146, 634, 88, (s, e) => RefreshAsync());
        AddActionButton("Configurar HA", 242, 634, 110, (s, e) => ConfigureHa());
        AddActionButton("Fechar", 360, 634, 80, (s, e) => panel.Hide());

        // Context Menu
        menu = new ContextMenuStrip();
        menu.Opening += (s, e) => RebuildContextMenu();
        taskbar.ContextMenuStrip = menu;
        taskbar.Segment.ContextMenuStrip = menu;
        tray.ContextMenuStrip = menu;

        taskbar.Segment.Click += (s, e) => ShowPanel();
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };

        posTimer.Tick += (s, e) => UpdatePosition();
        refreshTimer.Tick += (s, e) => RefreshAsync();
        tempDebounce.Tick += (s, e) =>
        {
            tempDebounce.Stop();
            if (pendingTemp.HasValue && !String.IsNullOrEmpty(pendingTempEntity))
            {
                double val = pendingTemp.Value;
                string eid = pendingTempEntity;
                pendingTemp = null;
                SendTempAsync(eid, val);
            }
        };

        posTimer.Start();
        refreshTimer.Start();
        UpdatePosition();
        if (String.IsNullOrEmpty(settings.Url) || String.IsNullOrEmpty(settings.Token))
            ConfigureHa();
        else
            RefreshAsync();
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    Button AddActionButton(string text, int x, int y, int w, EventHandler onClick)
    {
        var b = new Button
        {
            Text = text,
            Bounds = new Rectangle(x, y, w, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9f)
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(209, 219, 232);
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(233, 240, 250);
        b.Click += onClick;
        panel.Controls.Add(b);
        return b;
    }

    void LoadSettings()
    {
        if (TryLoadProtected(ConfigPath, out settings)) return;
        HaSettings imported;
        if (TryLoadProtected(SolarConfigPath, out imported) && !String.IsNullOrEmpty(imported.Url) && !String.IsNullOrEmpty(imported.Token))
        {
            settings = imported;
            try { SaveSettings(settings); } catch { }
        }
    }

    static bool TryLoadProtected(string file, out HaSettings result)
    {
        result = new HaSettings();
        try
        {
            if (!File.Exists(file)) return false;
            byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            var js = new JavaScriptSerializer();
            var d = js.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(plain));
            if (d == null) return false;
            if (d.ContainsKey("Url") && d["Url"] != null) result.Url = Convert.ToString(d["Url"]);
            if (d.ContainsKey("Token") && d["Token"] != null) result.Token = Convert.ToString(d["Token"]);
            if (d.ContainsKey("RoomOrder") && d["RoomOrder"] != null)
                result.RoomOrder = js.ConvertToType<string[]>(d["RoomOrder"]);
            return !String.IsNullOrEmpty(result.Url);
        }
        catch { return false; }
    }

    void SaveSettings(HaSettings s)
    {
        Directory.CreateDirectory(ProfileDir);
        string json = new JavaScriptSerializer().Serialize(s);
        byte[] enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), null, DataProtectionScope.CurrentUser);
        string tmp = ConfigPath + ".tmp";
        File.WriteAllBytes(tmp, enc);
        if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null);
        else File.Move(tmp, ConfigPath);
    }

    void UpdatePosition()
    {
        bool ok = taskbar.PositionOnTaskbar();
        if (tray.Visible != !ok) tray.Visible = !ok;
    }

    void ShowPanel()
    {
        if (panel.Visible) { panel.Activate(); return; }
        Rectangle anchor = taskbar.Visible
            ? taskbar.Bounds
            : new Rectangle(Cursor.Position.X, Cursor.Position.Y, 0, 0);
        var area = Screen.FromPoint(new Point(anchor.Left + anchor.Width / 2, anchor.Top)).WorkingArea;
        int clientHeight = Math.Min(PanelHeight, Math.Max(1, area.Height - (panel.Height - panel.ClientSize.Height) - 24));
        int clientWidth = PanelWidth + (clientHeight < PanelHeight ? SystemInformation.VerticalScrollBarWidth : 0);
        panel.ClientSize = new Size(clientWidth, clientHeight);
        panel.AutoScrollPosition = Point.Empty;
        int x = anchor.Left + (anchor.Width - panel.Width) / 2;
        x = Math.Max(area.Left + 12, Math.Min(x, area.Right - panel.Width - 12));
        int y = area.Bottom - panel.Height - 12;
        panel.Location = new Point(x, y);
        panel.Show();
        panel.Activate();
        RefreshAsync();
    }

    ClimateEntity ActiveClimate
    {
        get
        {
            var found = climates.FirstOrDefault(c => c.EntityId == activeEntityId);
            if (found != null) return found;
            var next = climates.FirstOrDefault(c => c.IsOn) ?? climates.FirstOrDefault();
            if (next != null) activeEntityId = next.EntityId;
            return next;
        }
    }

    async void RefreshAsync()
    {
        if (busy || airflowBusy || closed || String.IsNullOrEmpty(settings.Url) || String.IsNullOrEmpty(settings.Token)) return;
        busy = true;
        try
        {
            var data = await HaClient.GetClimates(settings);
            if (closed) return;
            climates = OrderedRooms(data, settings.RoomOrder);
            lastError = "";
            RenderAll();
        }
        catch (Exception ex)
        {
            if (closed) return;
            lastError = ex is InvalidOperationException ? ex.Message : "Sem conexão com o Home Assistant.";
            taskbar.Segment.DisplayText = "Ar · Offline";
            taskbar.Segment.IconColor = Color.FromArgb(248, 113, 113);
            statusLabel.Text = lastError;
            UpdatePosition();
        }
        finally { busy = false; }
    }

    void RenderAll()
    {
        RenderActiveRoom();
        RenderTaskbar();
        RenderTabs();
    }

    static string FormatWatts(double? watts)
    {
        if (!watts.HasValue) return "—";
        double w = watts.Value;
        return w >= 100 ? String.Format(HaClient.PtBr, "{0:N0} W", w) : String.Format(HaClient.PtBr, "{0:0.0} W", w);
    }

    void RenderTaskbar()
    {
        var activeList = climates.Where(c => c.IsOn).ToList();
        double totalWatts = climates.Where(c => c.PowerWatts.HasValue).Sum(c => c.PowerWatts.Value);
        bool hasAnyWatts = climates.Any(c => c.PowerWatts.HasValue);
        if (climates.Count == 0)
        {
            taskbar.Segment.DisplayText = "Ar · Nenhum";
            taskbar.Segment.IconColor = Color.FromArgb(148, 163, 184);
        }
        else if (activeList.Count == 0)
        {
            string wText = hasAnyWatts ? (" · " + FormatWatts(totalWatts)) : "";
            taskbar.Segment.DisplayText = "Ar: Off" + wText;
            taskbar.Segment.IconColor = Color.FromArgb(148, 163, 184);
            taskbar.Segment.ForeColor = Color.FromArgb(226, 232, 240);
        }
        else if (activeList.Count == 1)
        {
            var on = activeList[0];
            string wText = on.PowerWatts.HasValue ? (" · " + FormatWatts(on.PowerWatts)) : "";
            taskbar.Segment.DisplayText = String.Format(HaClient.PtBr, "{0} {1:0}°{2}", on.ShortName, on.TargetTemp, wText);
            taskbar.Segment.IconColor = UiHelper.ModeColor(on.State);
            taskbar.Segment.ForeColor = Color.FromArgb(125, 211, 252);
        }
        else
        {
            string wText = hasAnyWatts ? (" · " + FormatWatts(totalWatts)) : "";
            taskbar.Segment.DisplayText = String.Format(HaClient.PtBr, "Ar: {0} on{1}", activeList.Count, wText);
            taskbar.Segment.IconColor = UiHelper.ModeColor(activeList[0].State);
            taskbar.Segment.ForeColor = Color.FromArgb(125, 211, 252);
        }

        var lines = climates.Select(c =>
        {
            string amb = c.CurrentTemp.HasValue ? String.Format(HaClient.PtBr, "{0:0.0}°C", c.CurrentTemp.Value) : "—";
            string st = c.IsOn ? String.Format(HaClient.PtBr, "{0} ({1:0}°C)", UiHelper.ModeLabel(c.State), c.TargetTemp) : "Desligado";
            string pw = c.PowerWatts.HasValue ? (" · " + FormatWatts(c.PowerWatts)) : "";
            return String.Format("{0}: {1} · Amb {2}{3}", c.FriendlyName, st, amb, pw);
        });
        string tooltip = String.Join("\n", lines);
        tip.SetToolTip(taskbar.Segment, tooltip);
        tray.Text = taskbar.Segment.DisplayText;
        UpdatePosition();
    }

    static List<ClimateEntity> OrderedRooms(List<ClimateEntity> rooms, string[] order)
    {
        return rooms.OrderBy(c => {
            int index = Array.IndexOf(order, c.EntityId);
            return index < 0 ? Int32.MaxValue : index;
        }).ToList();
    }

    void MoveRoom(string id, int destination)
    {
        int source = climates.FindIndex(c => c.EntityId == id);
        if (source < 0 || destination < 0 || destination >= climates.Count || source == destination) return;
        var ids = climates.Select(c => c.EntityId).ToList();
        ids.RemoveAt(source);
        ids.Insert(destination, id);
        var previous = settings.RoomOrder;
        settings.RoomOrder = ids.Concat(previous.Except(ids)).ToArray();
        try { SaveSettings(settings); }
        catch
        {
            settings.RoomOrder = previous;
            MessageBox.Show(panel, "Não foi possível salvar a ordem dos ambientes.", "Monitor Ar Midea");
            return;
        }
        climates = OrderedRooms(climates, settings.RoomOrder);
        RenderTabs();
        RenderTaskbar();
    }

    sealed class RoomDrag
    {
        public string Id;
    }

    void EnableRoomOrdering(RoomTabButton tab)
    {
        tip.SetToolTip(tab, "Arraste para mudar a ordem ou clique com o botão direito.");
        tab.Click += (s, e) => {
            activeEntityId = (string)tab.Tag;
            RenderTabs();
            RenderActiveRoom();
        };
        Rectangle threshold = Rectangle.Empty;
        tab.MouseDown += (s, e) => {
            if (e.Button != MouseButtons.Left) return;
            var size = SystemInformation.DragSize;
            threshold = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
        };
        tab.MouseMove += (s, e) => {
            if (!tab.Capture || e.Button != MouseButtons.Left || threshold.IsEmpty ||
                threshold.Contains(e.Location) || climates.Count < 2) return;
            threshold = Rectangle.Empty;
            tab.Capture = false;
            tab.DoDragDrop(new RoomDrag { Id = (string)tab.Tag }, DragDropEffects.Move);
        };
        tab.AllowDrop = true;
        tab.DragEnter += (s, e) => {
            if (e.Data.GetDataPresent(typeof(RoomDrag))) e.Effect = DragDropEffects.Move;
        };
        tab.DragDrop += (s, e) => {
            var drag = e.Data.GetData(typeof(RoomDrag)) as RoomDrag;
            if (drag != null) MoveRoom(drag.Id, roomTabs.IndexOf(tab));
        };

        var moves = new ContextMenuStrip();
        var first = moves.Items.Add("Mover para o início", null, (s, e) => MoveRoom((string)tab.Tag, 0));
        var left = moves.Items.Add("Mover para a esquerda", null, (s, e) => MoveRoom((string)tab.Tag, roomTabs.IndexOf(tab) - 1));
        var right = moves.Items.Add("Mover para a direita", null, (s, e) => MoveRoom((string)tab.Tag, roomTabs.IndexOf(tab) + 1));
        moves.Opening += (s, e) => {
            int index = roomTabs.IndexOf(tab);
            first.Enabled = left.Enabled = index > 0;
            right.Enabled = index < roomTabs.Count - 1;
        };
        tab.ContextMenuStrip = moves;
        tab.Disposed += (s, e) => moves.Dispose();
    }

    void RenderTabs()
    {
        if (roomTabs.Count != climates.Count)
        {
            foreach (var oldTab in roomTabs) oldTab.Dispose();
            roomTabs.Clear();
            int count = Math.Max(1, climates.Count);
            int gap = 5;
            int tabW = (roomStrip.Width - gap * (count + 1)) / count;
            for (int i = 0; i < climates.Count; i++)
            {
                var tab = new RoomTabButton { Bounds = new Rectangle(gap + i * (tabW + gap), 5, tabW, roomStrip.Height - 10) };
                EnableRoomOrdering(tab);
                roomStrip.Controls.Add(tab);
                roomTabs.Add(tab);
            }
        }
        for (int i = 0; i < climates.Count && i < roomTabs.Count; i++)
        {
            var c = climates[i];
            var tab = roomTabs[i];
            tab.Tag = c.EntityId;
            tab.RoomName = c.ShortName;
            string pw = c.PowerWatts.HasValue ? FormatWatts(c.PowerWatts) : (c.CurrentTemp.HasValue ? String.Format(HaClient.PtBr, "{0:0}°C", c.CurrentTemp.Value) : "—");
            tab.SubText = c.IsOn ? String.Format(HaClient.PtBr, "{0:0}° · {1}", c.TargetTemp, pw) : ("Off · " + pw);
            tab.IsActive = c.EntityId == activeEntityId;
            tab.StatusDot = UiHelper.ModeColor(c.State);
            tab.Invalidate();
        }
    }

    void RenderActiveRoom()
    {
        var c = ActiveClimate;
        RenderAirflow(c);
        if (c == null)
        {
            roomTitle.Text = "Nenhum ar-condicionado";
            ambientLabel.Text = String.IsNullOrEmpty(lastError) ? "Aguardando Home Assistant..." : lastError;
            return;
        }
        suppressEvents = true;
        try
        {
            roomTitle.Text = c.FriendlyName.ToUpperInvariant();
            string amb = c.CurrentTemp.HasValue ? String.Format(HaClient.PtBr, "{0:0.0} °C", c.CurrentTemp.Value) : "—";
            ambientLabel.Text = String.Format("Ambiente: {0}  ·  Estado: {1}", amb, UiHelper.ModeLabel(c.State));
            string curKwh = c.CurrentEnergyKwh.HasValue ? String.Format(HaClient.PtBr, "  ·  Sessão: {0:0.00} kWh", c.CurrentEnergyKwh.Value) : "";
            string totKwh = c.TotalEnergyKwh.HasValue ? String.Format(HaClient.PtBr, "  ·  Total: {0:0.0} kWh", c.TotalEnergyKwh.Value) : "";
            powerLabel.Text = "Consumo em tempo real: " + FormatWatts(c.PowerWatts) + curKwh + totKwh;

            powerBtn.Caption = c.IsOn ? "Desligar" : "Ligar";
            powerBtn.Selected = c.IsOn;
            powerBtn.Accent = c.IsOn ? Color.FromArgb(239, 68, 68) : Color.FromArgb(16, 185, 129);
            powerBtn.Invalidate();

            targetTempLabel.Text = String.Format(HaClient.PtBr, "{0:0} °C", c.TargetTemp);
            tempBar.Min = c.MinTemp;
            tempBar.Max = c.MaxTemp;
            tempBar.Value = c.TargetTemp;
            tempBar.BorderColor = c.IsOn ? UiHelper.ModeColor(c.State) : Color.FromArgb(148, 163, 184);
            tempBar.FillColor = c.IsOn ? ControlPaint.Light(tempBar.BorderColor, 0.55f) : Color.FromArgb(203, 213, 225);
            tempBar.Invalidate();
            tempRangeLabel.Text = String.Format(HaClient.PtBr, "{0:0} °C                                                                               {1:0} °C", c.MinTemp, c.MaxTemp);

            // HVAC mode pills
            hvacFlow.Controls.Clear();
            string[] orderedModes = new[] { "cool", "auto", "dry", "heat", "fan_only", "off" }
                .Where(m => c.HvacModes.Contains(m)).Concat(c.HvacModes.Where(m => !new[] { "cool", "auto", "dry", "heat", "fan_only", "off" }.Contains(m))).ToArray();
            int mw = Math.Max(62, (hvacFlow.Width - orderedModes.Length * 6) / Math.Max(1, orderedModes.Length));
            foreach (var m in orderedModes)
            {
                var btn = new PillButton
                {
                    Caption = UiHelper.ModeLabel(m),
                    TagValue = m,
                    Selected = String.Equals(c.State, m, StringComparison.OrdinalIgnoreCase),
                    Accent = m == "off" ? Color.FromArgb(100, 116, 139) : UiHelper.ModeColor(m),
                    Size = new Size(mw, 32),
                    Margin = new Padding(0, 2, 5, 0)
                };
                string modeVal = m;
                btn.Click += (s, e) => SendHvacModeAsync(c.EntityId, modeVal);
                hvacFlow.Controls.Add(btn);
            }

            // Fan mode pills
            fanFlow.Controls.Clear();
            int fw = Math.Max(62, (fanFlow.Width - c.FanModes.Length * 6) / Math.Max(1, c.FanModes.Length));
            foreach (var f in c.FanModes)
            {
                var btn = new PillButton
                {
                    Caption = UiHelper.FanLabel(f),
                    TagValue = f,
                    Selected = String.Equals(c.FanMode, f, StringComparison.OrdinalIgnoreCase),
                    Accent = Color.FromArgb(59, 130, 246),
                    Size = new Size(fw, 32),
                    Margin = new Padding(0, 2, 5, 0)
                };
                string fanVal = f;
                btn.Click += (s, e) => SendFanModeAsync(c.EntityId, fanVal);
                fanFlow.Controls.Add(btn);
            }

            // Swing & Preset combos
            swingCombo.Items.Clear();
            int swingIdx = 0;
            for (int i = 0; i < c.SwingModes.Length; i++)
            {
                swingCombo.Items.Add(UiHelper.SwingLabel(c.SwingModes[i]));
                if (String.Equals(c.SwingModes[i], c.SwingMode, StringComparison.OrdinalIgnoreCase)) swingIdx = i;
            }
            if (swingCombo.Items.Count > 0) swingCombo.SelectedIndex = swingIdx;

            presetCombo.Items.Clear();
            int presetIdx = 0;
            for (int i = 0; i < c.PresetModes.Length; i++)
            {
                presetCombo.Items.Add(UiHelper.PresetLabel(c.PresetModes[i]));
                if (String.Equals(c.PresetModes[i], c.PresetMode, StringComparison.OrdinalIgnoreCase)) presetIdx = i;
            }
            if (presetCombo.Items.Count > 0) presetCombo.SelectedIndex = presetIdx;

            double totalW = climates.Where(x => x.PowerWatts.HasValue).Sum(x => x.PowerWatts.Value);
            statusLabel.Text = String.Format("{0} aparelhos: {1}  ·  Atualizado às {2}", climates.Count, FormatWatts(totalW), DateTime.Now.ToString("HH:mm:ss"));
        }
        finally { suppressEvents = false; }
    }

    static AirflowSelector[] AirflowTargets(IEnumerable<ClimateEntity> rooms, string roomId, bool group, bool vertical)
    {
        return rooms.Where(c => c.IsOn && (group || c.EntityId == roomId))
            .Select(c => vertical ? c.VerticalAirflow : c.HorizontalAirflow)
            .Where(selector => selector != null && selector.Available && selector.Options.Length > 0)
            .ToArray();
    }

    static void SetPositionButton(Button button, AirflowSelector[] targets, string position, bool sending)
    {
        button.Enabled = !sending && targets.Length > 0 && targets.All(selector => selector.Options.Contains(position));
        bool selected = targets.Length > 0 && targets.All(selector => selector.Position == position);
        button.BackColor = selected ? Color.FromArgb(14, 116, 144) : SystemColors.Control;
        button.ForeColor = selected ? Color.White : SystemColors.ControlText;
    }

    void RenderAirflow(ClimateEntity room)
    {
        string roomId = room == null ? "" : room.EntityId;
        bool group = allAirflow.Checked;
        allAirflow.Enabled = climates.Count > 1 && !airflowBusy;
        var vertical = AirflowTargets(climates, roomId, group, true);
        var horizontal = AirflowTargets(climates, roomId, group, false);
        for (int i = 0; i < verticalButtons.Length; i++)
            SetPositionButton(verticalButtons[i], vertical, AirflowPosition.Vertical[i], airflowBusy);
        SetPositionButton(verticalOffButton, vertical, "off", airflowBusy);

        horizontalOptions = horizontal.Length == 0 ? new string[0] : horizontal[0].Options
            .Where(option => horizontal.All(selector => selector.Options.Contains(option))).ToArray();
        horizontalCombo.BeginUpdate();
        horizontalCombo.Items.Clear();
        foreach (string option in horizontalOptions)
            horizontalCombo.Items.Add(option == "middle" ? "Centro" : AirflowPosition.Label(option));
        horizontalCombo.SelectedIndex = Array.FindIndex(horizontalOptions, option => horizontal.All(selector => selector.Position == option));
        horizontalCombo.Enabled = !airflowBusy && horizontalOptions.Length > 0;
        horizontalCombo.EndUpdate();

        if (group)
            airflowState.Text = String.Join("  ·  ", climates.Select(c => c.ShortName + ": " +
                (c.IsOn ? DescribeAirflow(c) : UiHelper.ModeLabel(c.State))));
        else if (room != null && room.IsOn)
            airflowState.Text = DescribeAirflow(room);
        else
            airflowState.Text = "Escolha um aparelho ligado para ajustar a posição.";
    }

    static string DescribeAirflow(ClimateEntity room)
    {
        var vertical = room.VerticalAirflow;
        var horizontal = room.HorizontalAirflow;
        return "Vertical " + (vertical == null ? "—" : AirflowPosition.Label(vertical.Position)) +
            " / Horizontal " + (horizontal == null ? "—" : horizontal.Position == "middle" ? "Centro" : AirflowPosition.Label(horizontal.Position));
    }

    async void ApplyAirflow(bool vertical, string position)
    {
        var room = ActiveClimate;
        if (room == null || closed || airflowBusy) return;
        bool group = allAirflow.Checked;
        var connection = settings;
        airflowBusy = true;
        RenderAirflow(room);
        statusLabel.Text = "Ajustando posição da aleta...";
        try
        {
            var fresh = await HaClient.GetClimates(connection);
            var targets = AirflowTargets(fresh, room.EntityId, group, vertical);
            if (targets.Length == 0 || targets.Any(selector => !selector.Options.Contains(position)))
                throw new InvalidOperationException("Posição indisponível nos aparelhos selecionados.");

            var ids = targets.Where(selector => selector.Position != position).Select(selector => selector.EntityId).ToArray();
            if (ids.Length > 0)
            {
                await HaClient.CallService(connection, "select_option", new Dictionary<string, object>
                {
                    { "entity_id", ids }, { "option", position }
                }, "select");
                await Task.Delay(450);
                fresh = await HaClient.GetClimates(connection);
            }

            if (closed || connection != settings) return;
            climates = OrderedRooms(fresh, settings.RoomOrder);
            RenderAll();
            var confirmed = new HashSet<string>(AirflowTargets(fresh, room.EntityId, group, vertical)
                .Where(selector => selector.Position == position).Select(selector => selector.EntityId));
            statusLabel.Text = targets.All(selector => confirmed.Contains(selector.EntityId))
                ? "Posição confirmada pelo Home Assistant."
                : "Comando enviado. Posição ainda sem confirmação.";
        }
        catch (Exception ex)
        {
            if (!closed) statusLabel.Text = "Erro no ajuste da aleta: " + ex.Message;
        }
        finally
        {
            airflowBusy = false;
            if (!closed) RenderAirflow(ActiveClimate);
        }
    }

    void NudgeTemp(double delta)
    {
        var c = ActiveClimate;
        if (c == null) return;
        double next = Math.Max(c.MinTemp, Math.Min(c.MaxTemp, c.TargetTemp + delta));
        SetTargetTemp(next);
    }

    void SetTargetTemp(double target)
    {
        var c = ActiveClimate;
        if (c == null) return;
        c.TargetTemp = Math.Max(c.MinTemp, Math.Min(c.MaxTemp, target));
        RenderActiveRoom();
        RenderTaskbar();
        pendingTemp = c.TargetTemp;
        pendingTempEntity = c.EntityId;
        tempDebounce.Stop();
        tempDebounce.Start();
    }

    async void SendTempAsync(string entityId, double temp)
    {
        statusLabel.Text = String.Format(HaClient.PtBr, "Ajustando temperatura para {0:0} °C...", temp);
        try
        {
            await HaClient.CallService(settings, "set_temperature", new Dictionary<string, object> { { "entity_id", entityId }, { "temperature", temp } });
            await Task.Delay(500);
            RefreshAsync();
        }
        catch (Exception ex) { statusLabel.Text = "Erro: " + ex.Message; }
    }

    void ToggleActivePower()
    {
        var c = ActiveClimate;
        if (c == null) return;
        SendHvacModeAsync(c.EntityId, c.IsOn ? "off" : "cool");
    }

    async void SendHvacModeAsync(string entityId, string mode)
    {
        statusLabel.Text = "Alterando modo para " + UiHelper.ModeLabel(mode) + "...";
        try
        {
            await HaClient.CallService(settings, "set_hvac_mode", new Dictionary<string, object> { { "entity_id", entityId }, { "hvac_mode", mode } });
            var c = climates.FirstOrDefault(x => x.EntityId == entityId);
            if (c != null) { c.State = mode; RenderAll(); }
            await Task.Delay(600);
            RefreshAsync();
        }
        catch (Exception ex) { statusLabel.Text = "Erro: " + ex.Message; }
    }

    async void SendFanModeAsync(string entityId, string fan)
    {
        statusLabel.Text = "Alterando ventilação para " + UiHelper.FanLabel(fan) + "...";
        try
        {
            await HaClient.CallService(settings, "set_fan_mode", new Dictionary<string, object> { { "entity_id", entityId }, { "fan_mode", fan } });
            var c = climates.FirstOrDefault(x => x.EntityId == entityId);
            if (c != null) { c.FanMode = fan; RenderActiveRoom(); }
            await Task.Delay(500);
            RefreshAsync();
        }
        catch (Exception ex) { statusLabel.Text = "Erro: " + ex.Message; }
    }

    async void ApplySwing()
    {
        var c = ActiveClimate;
        if (c == null || swingCombo.SelectedIndex < 0 || swingCombo.SelectedIndex >= c.SwingModes.Length) return;
        string val = c.SwingModes[swingCombo.SelectedIndex];
        statusLabel.Text = "Alterando oscilação...";
        try
        {
            await HaClient.CallService(settings, "set_swing_mode", new Dictionary<string, object> { { "entity_id", c.EntityId }, { "swing_mode", val } });
            c.SwingMode = val;
            statusLabel.Text = "Oscilação: " + UiHelper.SwingLabel(val);
        }
        catch (Exception ex) { statusLabel.Text = "Erro: " + ex.Message; }
    }

    async void ApplyPreset()
    {
        var c = ActiveClimate;
        if (c == null || presetCombo.SelectedIndex < 0 || presetCombo.SelectedIndex >= c.PresetModes.Length) return;
        string val = c.PresetModes[presetCombo.SelectedIndex];
        statusLabel.Text = "Alterando função especial...";
        try
        {
            await HaClient.CallService(settings, "set_preset_mode", new Dictionary<string, object> { { "entity_id", c.EntityId }, { "preset_mode", val } });
            c.PresetMode = val;
            statusLabel.Text = "Função: " + UiHelper.PresetLabel(val);
        }
        catch (Exception ex) { statusLabel.Text = "Erro: " + ex.Message; }
    }

    async void TurnOffAll()
    {
        var targets = climates.Where(c => c.IsOn).ToList();
        if (targets.Count == 0) { statusLabel.Text = "Todos os aparelhos já estão desligados."; return; }
        statusLabel.Text = "Desligando todos os aparelhos...";
        try
        {
            foreach (var c in targets)
                await HaClient.CallService(settings, "set_hvac_mode", new Dictionary<string, object> { { "entity_id", c.EntityId }, { "hvac_mode", "off" } });
            await Task.Delay(600);
            RefreshAsync();
        }
        catch (Exception ex) { statusLabel.Text = "Erro: " + ex.Message; }
    }

    void RebuildContextMenu()
    {
        menu.Items.Clear();
        menu.Items.Add("Abrir painel de controle", null, (s, e) => ShowPanel());
        if (climates.Count > 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            foreach (var c in climates)
            {
                string eid = c.EntityId;
                string label = String.Format("{0} ({1})", c.FriendlyName, c.IsOn ? ("Desligar · " + c.TargetTemp + "°C") : "Ligar");
                menu.Items.Add(label, null, (s, e) => SendHvacModeAsync(eid, c.IsOn ? "off" : "cool"));
            }
            menu.Items.Add("Desligar todos", null, (s, e) => TurnOffAll());
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Atualizar", null, (s, e) => RefreshAsync());
        menu.Items.Add("Configurar Home Assistant", null, (s, e) => ConfigureHa());
        menu.Items.Add("Sair", null, (s, e) => ExitThread());
    }

    void ConfigureHa()
    {
        using (var dlg = new Form
        {
            Text = "Monitor Ar Midea · Home Assistant",
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(460, 210),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Font = new Font("Segoe UI", 10)
        })
        {
            dlg.Controls.Add(new Label { Text = "Endereço do Home Assistant", Bounds = new Rectangle(16, 14, 420, 22) });
            var urlBox = new TextBox { Text = settings.Url, Bounds = new Rectangle(16, 38, 428, 28) };
            dlg.Controls.Add(urlBox);

            dlg.Controls.Add(new Label { Text = "Token de acesso de longa duração", Bounds = new Rectangle(16, 76, 420, 22) });
            var tokBox = new TextBox { Text = settings.Token, UseSystemPasswordChar = true, Bounds = new Rectangle(16, 100, 428, 28) };
            dlg.Controls.Add(tokBox);

            var save = new Button { Text = "Salvar e conectar", Bounds = new Rectangle(236, 150, 128, 34), DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancelar", Bounds = new Rectangle(370, 150, 74, 34), DialogResult = DialogResult.Cancel };
            dlg.Controls.Add(save);
            dlg.Controls.Add(cancel);
            dlg.AcceptButton = save;

            if (dlg.ShowDialog() == DialogResult.OK)
            {
                var next = new HaSettings { Url = urlBox.Text.Trim().TrimEnd('/'), Token = tokBox.Text.Trim(), RoomOrder = settings.RoomOrder };
                if (!String.IsNullOrEmpty(next.Url) && !String.IsNullOrEmpty(next.Token))
                {
                    settings = next;
                    try { SaveSettings(settings); } catch { }
                    RefreshAsync();
                }
            }
        }
    }

    protected override void ExitThreadCore()
    {
        closed = true;
        posTimer.Dispose();
        refreshTimer.Dispose();
        tempDebounce.Dispose();
        tip.Dispose();
        menu.Dispose();
        tray.Visible = false;
        tray.Dispose();
        panel.Dispose();
        taskbar.Dispose();
        base.ExitThreadCore();
    }

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test")
        {
            if (UiHelper.ShortRoomName("Ar-Quarto") != "Quarto") return 1;
            if (UiHelper.ShortRoomName("Sala de Estar") != "Sala") return 1;
            if (UiHelper.ModeLabel("cool") != "Resfriar") return 1;
            if (UiHelper.FanLabel("full") != "Turbo") return 1;
            if (!AirflowPosition.Vertical.SequenceEqual(new[] { "up", "up_mid", "middle", "down_mid", "down" })) return 1;
            if (AirflowPosition.Label("middle") != "3 · Centro") return 1;
            return 0;
        }
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool created;
        using (var mutex = new Mutex(true, @"Local\MonitorArMidea", out created))
        {
            if (created) using (var app = new MideaMonitorApp())
            {
                if (args.Contains("--show")) app.ShowPanel();
                Application.Run(app);
            }
        }
        return 0;
    }
}
