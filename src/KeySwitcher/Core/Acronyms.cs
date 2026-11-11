namespace KeySwitcher.Core;

/// <summary>
/// Абревіатури (Ж17): слово великими літерами виправляється, лише якщо в іншій розкладці воно — відома
/// абревіатура («ЗВА» → «PDF», «PCE» → «ЗСУ»). Список загальний (техніка, бізнес, наука, державні установи),
/// складений не за корпусом стенда. Римські числа — за правилом.
/// </summary>
public static class Acronyms
{
    private static readonly HashSet<string> En = new(StringComparer.Ordinal)
    {
        // Техніка й формати
        "AI", "AGI", "API", "SDK", "IDE", "CLI", "GUI", "UI", "UX", "OS", "PC", "IT", "ID", "IP", "TCP", "UDP",
        "HTTP", "HTTPS", "FTP", "SSH", "SSL", "TLS", "DNS", "VPN", "LAN", "WAN", "WIFI", "USB", "CPU", "GPU", "TPU",
        "RAM", "ROM", "SSD", "HDD", "LED", "LCD", "OLED", "TV", "GPS", "SMS", "MMS", "PIN", "ATM", "URL", "URI",
        "PDF", "CSV", "XML", "JSON", "YAML", "TOML", "HTML", "CSS", "JS", "TS", "SQL", "PHP", "REST", "SOAP",
        "CRUD", "ORM", "MVC", "MVVM", "OOP", "TDD", "BDD", "CI", "CD", "SRE", "SLA", "SLO", "VM", "VPS", "CDN",
        "AWS", "GCP", "IAM", "SSO", "MFA", "OTP", "JWT", "SAML", "LDAP", "ACL", "RBAC", "XSS", "CSRF", "DDOS",
        "CVE", "OWASP", "NIST", "SIEM", "EDR", "WAF", "OCR", "ASR", "TTS", "STT", "RAG", "LLM", "NLP", "ML", "GPT",
        "CNN", "RNN", "GAN", "LSTM", "BERT", "VR", "AR", "XR", "PNG", "JPG", "JPEG", "GIF", "SVG", "BMP", "TIFF",
        "ZIP", "RAR", "DOC", "DOCX", "XLS", "XLSX", "PPT", "PPTX", "TXT", "RTF", "MD", "UTF", "ASCII", "RGB", "CMYK",
        "HEX", "DPI", "PPI", "FPS", "RPG", "MMO", "MMORPG", "NPC", "DLC", "AAA", "QR", "NFC", "RFID", "IOT", "BIOS",
        "MAC", "IPAD", "SIM", "ISO", "IEC", "ANSI", "IEEE", "ACM", "ISBN", "ISSN", "DOI", "APA", "MLA",
        // Бізнес і керування
        "CEO", "CFO", "CTO", "COO", "CIO", "CMO", "CHRO", "HR", "PR", "QA", "PM", "AM", "VIP", "HQ", "FAQ", "KPI",
        "OKR", "ROI", "ROE", "ROA", "CRM", "ERP", "MVP", "B2B", "NPS", "CSAT", "CAC", "LTV", "ARPU", "MRR", "ARR",
        "EBITDA", "CAPEX", "OPEX", "FMCG", "RFP", "RFQ", "SOW", "NDA", "MOU", "LLC", "LTD", "INC", "PLC", "NGO",
        "IPO", "ESG", "CSR", "GAAP", "IFRS", "CFA", "ACCA", "PMP", "PMI", "PMBOK", "ITIL", "TOGAF", "SWOT", "PEST",
        "PESTLE", "SMART", "SEO", "SEM", "SMM", "PPC", "CPC", "CPM", "CTR", "UGC", "CTA", "DM", "RSVP", "PTO", "ETA",
        "EOD", "TBD", "TBA", "FYI", "ASAP", "BTW", "IMO", "WFH", "AFK", "LOL", "DIY", "PS", "MBA", "BA", "MA", "MSC",
        "PHD", "CV", "VAT", "GDP", "KYC", "AML", "GDPR", "HIPAA",
        // Організації й країни
        "EU", "UK", "USA", "US", "UN", "NATO", "WHO", "IMF", "WTO", "OECD", "EBRD", "ECB", "FED", "NASA", "FBI", // DevSkim: ignore DS187371 - абревіатура банку у списку слів, не режим шифру
        "CIA", "UNICEF", "UNESCO", "MIT", "IBM", "HP", "AMD", "BBC", "CNN", "BMW", "DNA", "RNA", "HIV", "AIDS",
        "COVID", "IQ", "EQ",
    };

    private static readonly HashSet<string> Uk = new(StringComparer.Ordinal)
    {
        "ЗСУ", "СБУ", "ЄС", "США", "ООН", "НАТО", "ВВП", "ПДВ", "ПДФО", "ЄСВ", "ФОП", "ТОВ", "ПП", "АТ", "ПАТ",
        "ПРАТ", "ДП", "ЗНО", "НМТ", "ЗВО", "ВНЗ", "МОН", "МОЗ", "НБУ", "КМУ", "ВРУ", "ВР", "ЄДРПОУ", "ІПН",
        "РНОКПП", "ДСНС", "НПУ", "МВС", "ЗМІ", "ГО", "ОСББ", "ЄБРР", "МВФ", "ЮНЕСКО", "ВООЗ", "КЕП", "ЕЦП", "ОДА",
        "ОТГ", "ТЦК", "ЦНАП", "НАН", "НДІ", "ШІ", "ПК", "ІТ", "ОС", "ПЗ", "БД", "СРСР", "РФ", "ДТЕК", "АЕС", "ГЕС",
        "ТЕС", "ДНК", "РНК", "ВІЛ", "СНІД", "ПТУ", "КНУ", "ЛНУ", "КПІ", "ЖКГ", "ЄЕС",
    };

    private static readonly HashSet<string> Ru = new(StringComparer.Ordinal)
    {
        "США", "ООН", "НАТО", "ВВП", "СССР", "РФ", "ЕС", "СМИ", "ВУЗ", "МГУ", "РАН", "ИИ", "ПК", "ОС", "БД", "ПО",
        "ТВ", "ЦБ", "МВД", "ФСБ", "ГОСТ", "НДС", "ООО", "ЗАО", "ОАО", "ПАО", "ИП", "СНГ", "КПСС", "ВОЗ", "МВФ",
        "ЮНЕСКО", "ЖКХ", "ГИБДД", "МЧС", "АЭС", "ГЭС", "ТЭЦ", "ДНК", "РНК", "ЭВМ", "ВИЧ", "СПИД", "НИИ", "ЕГЭ",
    };

    private static HashSet<string>? For(Lang lang) => lang switch { Lang.En => En, Lang.Uk => Uk, Lang.Ru => Ru, _ => null };

    /// <summary>Слово (великими, без знаків на краях) — абревіатура мови lang.</summary>
    public static bool Contains(Lang lang, string upper)
    {
        if (upper.Length < 2) return false;
        if (lang == Lang.En && IsRoman(upper)) return true;
        return For(lang)?.Contains(upper) == true;
    }

    /// <summary>Римське число від II (II, IV, XIX, XXI…).</summary>
    public static bool IsRoman(string s)
    {
        if (s.Length < 2) return false;
        int total = 0, prev = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            int v = s[i] switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, 'C' => 100, 'D' => 500, 'M' => 1000, _ => 0 };
            if (v == 0) return false;
            total += v < prev ? -v : v;
            prev = Math.Max(prev, v);
        }
        return total > 1 && total < 4000 && ToRoman(total) == s;
    }

    private static string ToRoman(int n)
    {
        var map = new (int, string)[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
            (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") };
        var sb = new System.Text.StringBuilder();
        foreach (var (v, r) in map)
            while (n >= v) { sb.Append(r); n -= v; }
        return sb.ToString();
    }
}
