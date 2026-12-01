using System.Globalization;
using Microsoft.Extensions.Options;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using ServiceDesk.Application.Features.Reports;

namespace ServiceDesk.Infrastructure.Reports;

public class ReportOptions
{
    public const string Section = "Reports";

    /// <summary>Font with Arabic glyphs. Tahoma/Arial ship with Windows; on Linux install e.g. Noto Naskh Arabic.</summary>
    public string FontFamily { get; set; } = "Tahoma";

    /// <summary>Font files registered at start-up (regular + bold). Defaults to Windows' Tahoma.
    /// On Linux point these at an Arabic font, e.g. /usr/share/fonts/truetype/noto/NotoNaskhArabic-Regular.ttf.</summary>
    public string[] FontFiles { get; set; } = [@"C:\Windows\Fonts\tahoma.ttf", @"C:\Windows\Fonts\tahomabd.ttf"];
    public string CenterName { get; set; } = "مركز خدمات التقنية";
}

/// <summary>Monthly report as an A4 Arabic (right-to-left) PDF.</summary>
public class QuestPdfReportRenderer : IReportRenderer
{
    private const string Primary = "#1F4E79";
    private const string Muted = "#6B7280";
    private const string Border = "#D1D5DB";
    private const string Good = "#15803D";
    private const string Bad = "#B91C1C";

    private readonly ReportOptions _options;

    public QuestPdfReportRenderer(IOptions<ReportOptions> options)
    {
        _options = options.Value;
        // Free Community license: individuals, non-profits, and organizations under USD 1M annual revenue.
        QuestPDF.Settings.License = LicenseType.Community;
        RegisterFonts(_options.FontFiles);
    }

    private static readonly object FontLock = new();
    private static readonly HashSet<string> RegisteredFonts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>QuestPDF only knows fonts it was given; register the Arabic font files once per process.</summary>
    private static void RegisterFonts(IEnumerable<string> files)
    {
        lock (FontLock)
        {
            foreach (var file in files.Where(File.Exists))
            {
                if (!RegisteredFonts.Add(file)) continue;
                using var stream = File.OpenRead(file);
                QuestPDF.Drawing.FontManager.RegisterFontFromStream(stream);
            }
        }
    }

    public byte[] RenderMonthlyPdf(KpiReport report) => Build(report).GeneratePdf();

    /// <summary>Page images, used for visual checks of the layout.</summary>
    public IEnumerable<byte[]> RenderMonthlyImages(KpiReport report) =>
        Build(report).GenerateImages(new ImageGenerationSettings { RasterDpi = 110 });

    private Document Build(KpiReport r) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.ContentFromRightToLeft();
        page.DefaultTextStyle(t => t.FontFamily(_options.FontFamily).FontSize(10).FontColor(Colors.Black));

        page.Header().PaddingBottom(10).BorderBottom(1.5f).BorderColor(Primary).Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                c.Item().Text(_options.CenterName).FontSize(18).Bold().FontColor(Primary);
                c.Item().Text($"التقرير الشهري — {r.PeriodLabel}").FontSize(13).SemiBold();
            });
            row.ConstantItem(150).AlignLeft().AlignMiddle()
                .Text($"أُنشئ: {r.GeneratedAt:yyyy/MM/dd HH:mm} UTC").FontSize(8).FontColor(Muted);
        });

        page.Content().PaddingTop(14).Column(col =>
        {
            col.Spacing(16);
            Section(col, "المؤشرات مقابل المستهدفات", c => KpiTable(c, r));
            Section(col, "ملخص الفترة", c => TotalsTable(c, r));
            Section(col, "الالتزام بوقت الحل", c => SlaTable(c, r));
            Section(col, "حسب الأولوية", c => PriorityTable(c, r));
            Section(col, "أكثر المشاكل تكراراً", c => IssuesTable(c, r));
            if (r.Technicians.Count > 0) Section(col, "أداء الفنيين (مالك التذكرة)", c => TechniciansTable(c, r));
            Section(col, "دقة الاقتراحات الذكية", c => c.Text(r.AiSuggestions.Percent is { } pct
                    ? $"{F(pct)}% من {N(r.AiSuggestions.Decided)} اقتراحاً قُرّر بشأنه"
                    : "[تُعبأ بعد التشغيل]")
                .FontColor(r.AiSuggestions.Percent is null ? Muted : Colors.Black));
            Section(col, "التوصيات", c => Recommendations(c, r));
        });

        page.Footer().AlignCenter().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
            t.Span("صفحة ");
            t.CurrentPageNumber();
            t.Span(" من ");
            t.TotalPages();
        });
    }));

    // ---------------- Sections ----------------

    private static void KpiTable(IContainer c, KpiReport r) => c.Table(t =>
    {
        t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.RelativeColumn(2); cd.RelativeColumn(2); cd.RelativeColumn(2); });
        HeaderRow(t, "المؤشر", "القيمة", "المستهدف", "الحالة");
        foreach (var k in r.Kpis)
        {
            Cell(t).Text(k.Title);
            Cell(t).Text(Format(k.Value, k.Unit));
            // Words instead of ≥ / ≤: bidi mirroring makes those symbols ambiguous in right-to-left text.
            Cell(t).Text(k.Direction == KpiDirection.AtMost
                ? (k.Target == 0 ? "صفر" : $"{Format(k.Target, k.Unit)} فأقل")
                : $"{Format(k.Target, k.Unit)} فأكثر");
            Cell(t).Text(k.Met switch { true => "محقق", false => "غير محقق", null => "لا بيانات" })
                .SemiBold().FontColor(k.Met switch { true => Good, false => Bad, null => Muted });
        }
    });

    private static void TotalsTable(IContainer c, KpiReport r) => c.Table(t =>
    {
        t.ColumnsDefinition(cd => { for (var i = 0; i < 6; i++) cd.RelativeColumn(); });
        HeaderRow(t, "الواردة", "المحلولة", "المغلقة", "الملغاة", "المفتوحة الآن", "بوابة / هاتف");
        Cell(t).Text(N(r.Totals.Received));
        Cell(t).Text(N(r.Totals.Resolved));
        Cell(t).Text(N(r.Totals.Closed));
        Cell(t).Text(N(r.Totals.Cancelled));
        Cell(t).Text(N(r.Totals.OpenNow));
        Cell(t).Text($"{N(r.Channels.Portal)} / {N(r.Channels.Phone)}");
    });

    /// <summary>Resolved tickets by how they met the time: within the set time, within an extended time, or late.</summary>
    private static void SlaTable(IContainer c, KpiReport r) => c.Table(t =>
    {
        t.ColumnsDefinition(cd => { for (var i = 0; i < 3; i++) cd.RelativeColumn(); });
        HeaderRow(t, "ضمن الوقت المحدد", "ضمن الوقت الممدد", "متأخرة");
        Cell(t).Text(N(r.Sla.OnTime)).FontColor(Good);
        Cell(t).Text(N(r.Sla.WithinExtension));
        Cell(t).Text(N(r.Sla.Late)).FontColor(r.Sla.Late > 0 ? Bad : Muted);
    });

    private static void PriorityTable(IContainer c, KpiReport r) => c.Table(t =>
    {
        t.ColumnsDefinition(cd => { cd.RelativeColumn(2); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(2); cd.RelativeColumn(2); });
        HeaderRow(t, "الأولوية", "الواردة", "المحلولة", "الالتزام بالأزمنة", "متوسط زمن الحل (ساعة)");
        foreach (var p in r.ByPriority)
        {
            Cell(t).Text($"{p.Code} {p.Name}");
            Cell(t).Text(N(p.Received));
            Cell(t).Text(N(p.Resolved));
            Cell(t).Text(Format(p.CompliancePercent, "%"));
            Cell(t).Text(p.AverageResolutionHours is { } h ? F(h) : "—");
        }
    });

    private static void IssuesTable(IContainer c, KpiReport r) => c.Table(t =>
    {
        t.ColumnsDefinition(cd => { cd.RelativeColumn(5); cd.RelativeColumn(); });
        HeaderRow(t, "الفئة", "العدد");
        if (r.TopIssues.Items.Count == 0)
        {
            Cell(t).Text("لا توجد بلاغات في الفترة").FontColor(Muted);
            Cell(t).Text("");
        }
        foreach (var i in r.TopIssues.Items)
        {
            Cell(t).Text(i.Category);
            Cell(t).Text(N(i.Count));
        }
    });

    private static void TechniciansTable(IContainer c, KpiReport r) => c.Table(t =>
    {
        t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.RelativeColumn(); cd.RelativeColumn(2); cd.RelativeColumn(2); cd.RelativeColumn(); });
        HeaderRow(t, "الفني", "المحلولة", "من أول تعامل", "متوسط الرضا", "مصعّدة");
        foreach (var tech in r.Technicians)
        {
            Cell(t).Text(tech.Technician.FullName);
            Cell(t).Text(N(tech.Resolved));
            Cell(t).Text(Format(tech.FcrPercent, "%"));
            Cell(t).Text(Format(tech.AverageRating, "/5"));
            Cell(t).Text(N(tech.Escalated));
        }
    });

    private static void Recommendations(IContainer c, KpiReport r) => c.Column(list =>
    {
        list.Spacing(4);
        if (r.Recommendations.Count == 0) list.Item().Text("كل المؤشرات ضمن المستهدف.").FontColor(Good);
        foreach (var rec in r.Recommendations)
            list.Item().Row(row =>
            {
                row.ConstantItem(12).Text("•").FontColor(Primary);
                row.RelativeItem().Text(rec);
            });
    });

    // ---------------- Building blocks ----------------

    private static void Section(ColumnDescriptor col, string title, Action<IContainer> body) =>
        col.Item().Column(section =>
        {
            section.Spacing(6);
            section.Item().Text(title).FontSize(12).Bold().FontColor(Primary);
            body(section.Item());
        });

    private static void HeaderRow(TableDescriptor table, params string[] titles) =>
        table.Header(h =>
        {
            foreach (var title in titles)
                h.Cell().Background(Primary).PaddingVertical(5).PaddingHorizontal(6).Text(title).FontColor(Colors.White).SemiBold();
        });

    private static IContainer Cell(TableDescriptor table) =>
        table.Cell().BorderBottom(0.5f).BorderColor(Border).PaddingVertical(5).PaddingHorizontal(6);

    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string F(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Format(double? value, string unit) => value switch
    {
        null => "—",
        _ when unit == "%" => F(value.Value) + "%",
        _ when unit == "/5" => value.Value.ToString("0.0#", CultureInfo.InvariantCulture) + " / 5",
        _ => value.Value.ToString("0", CultureInfo.InvariantCulture),
    };
}
