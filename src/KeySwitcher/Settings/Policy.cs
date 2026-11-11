using System.Reflection;
using System.Text;
using System.Text.Json;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Settings;

/// <summary>
/// Налаштування від адміністратора (Г5): <c>%ProgramData%\KeySwitcher\policy.json</c>.
/// <code>
/// {
///   "defaults": { "ExcludedProcesses": ["1cv8.exe"] },   // типові значення, користувач може змінити
///   "locked":   { "RussianEnabled": false }              // примусові значення, змінити не можна
/// }
/// </code>
/// Ключі — назви властивостей <see cref="AppSettings"/> (без різниці регістру). Кожне типове значення
/// застосовується один раз; списки з <c>defaults</c> доповнюють список користувача, з <c>locked</c> — замінюють.
/// Битий файл записується в журнал і не застосовується зовсім; невідомий ключ чи значення не того типу — // журнал
/// пропускається лише цей ключ.
/// </summary>
public sealed class Policy
{
    public const string FileName = "policy.json";

    /// <summary>Службові властивості, які адміністратор не задає.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(AppSettings.AppliedPolicyDefaults), nameof(AppSettings.DefaultExclusionsApplied),
        nameof(AppSettings.DeclinedUpdateVersion)
    };

    private static readonly Dictionary<string, PropertyInfo> Properties = typeof(AppSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && !Reserved.Contains(p.Name))
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly Dictionary<string, (PropertyInfo Property, JsonElement Value)> _defaults;
    private readonly Dictionary<string, (PropertyInfo Property, JsonElement Value)> _locked;

    private Policy(Dictionary<string, (PropertyInfo, JsonElement)> defaults,
        Dictionary<string, (PropertyInfo, JsonElement)> locked, IReadOnlyList<string> warnings)
    {
        _defaults = defaults;
        _locked = locked;
        Warnings = warnings;
    }

    public static Policy Empty { get; } = new(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), Array.Empty<string>());

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KeySwitcher", FileName);

    public bool IsEmpty => _defaults.Count == 0 && _locked.Count == 0;

    /// <summary>Пропущені ключі (невідомі або з хибним значенням).</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Назви заблокованих властивостей (як у <see cref="AppSettings"/>).</summary>
    public IReadOnlySet<string> LockedKeys => _locked.Values.Select(v => v.Property.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> DefaultKeys => _defaults.Values.Select(v => v.Property.Name).ToList();

    public bool IsLocked(string property) => _locked.ContainsKey(property);

    /// <summary>
    /// Прочитати файл. Немає файлу — порожня політика; битий — журнал і порожня політика. Файл у %ProgramData%
    /// (типовий шлях), який можуть змінити не лише адміністратори, не застосовується зовсім (S-01).
    /// </summary>
    public static Policy Load(string? path = null) =>
        Load(path ?? DefaultPath, requireAdminOwned: path is null || AdminFileTrust.AppliesTo(path));

    internal static Policy Load(string path, bool requireAdminOwned)
    {
        try
        {
            if (!File.Exists(path)) return Empty;
            if (requireAdminOwned && AdminFileTrust.Check(path) is { } reason)
            {
                Log.Error($"policy.json не застосовано: його можуть змінити не лише адміністратори — {reason}. " +
                          "Права на файл і теку: запис лише для Адміністраторів і SYSTEM."); // журнал
                return Empty;
            }
            var policy = Parse(File.ReadAllText(path, Encoding.UTF8));
            foreach (var warning in policy.Warnings) Log.Error("policy.json: " + warning);
            Log.Info($"policy.json: типових значень {policy._defaults.Count}, заблоковано {policy._locked.Count}");
            return policy;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or IOException or UnauthorizedAccessException)
        {
            Log.Error("policy.json не застосовано: " + path, ex);
            return Empty;
        }
    }

    /// <summary>Розібрати текст політики. Битий JSON чи неправильна будова — <see cref="FormatException"/>.</summary>
    public static Policy Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json.TrimStart('﻿'), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException ex)
        {
            throw new FormatException("файл не є правильним JSON: " + ex.Message, ex); // журнал
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException("корінь має бути об'єктом { \"defaults\": {…}, \"locked\": {…} }"); // журнал
            var warnings = new List<string>();
            var defaults = new Dictionary<string, (PropertyInfo, JsonElement)>(StringComparer.OrdinalIgnoreCase);
            var locked = new Dictionary<string, (PropertyInfo, JsonElement)>(StringComparer.OrdinalIgnoreCase);
            foreach (var section in doc.RootElement.EnumerateObject())
            {
                var target = section.Name.Equals("defaults", StringComparison.OrdinalIgnoreCase) ? defaults
                    : section.Name.Equals("locked", StringComparison.OrdinalIgnoreCase) ? locked
                    : null;
                if (target is null)
                {
                    warnings.Add($"невідомий розділ «{section.Name}» (є лише defaults і locked)"); // журнал
                    continue;
                }
                if (section.Value.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"розділ «{section.Name}» має бути об'єктом"); // журнал
                foreach (var item in section.Value.EnumerateObject())
                {
                    if (!Properties.TryGetValue(item.Name, out var property))
                    {
                        warnings.Add($"{section.Name}: невідомий параметр «{item.Name}»"); // журнал
                        continue;
                    }
                    if (!TryConvert(item.Value, property, out var converted))
                    {
                        warnings.Add($"{section.Name}: значення «{item.Name}» не того типу"); // журнал
                        continue;
                    }
                    if (IsHotkey(property) && HotkeyError(converted as string) is { } hotkeyError)
                    {
                        warnings.Add($"{section.Name}: гаряча клавіша «{item.Name}» не застосована — {hotkeyError}"); // журнал
                        continue;
                    }
                    target[property.Name] = (property, item.Value.Clone());
                }
            }
            return new Policy(defaults, locked, warnings);
        }
    }

    private static bool IsHotkey(PropertyInfo property) =>
        property.PropertyType == typeof(string) && property.Name.StartsWith("Hotkey", StringComparison.Ordinal);

    /// <summary>
    /// S-08: гаряча клавіша з політики. Нерозпізнаний текст (Parse мовчки дав би «немає») чи комбінація, яку
    /// <see cref="Core.Hotkey.Validate"/> не дозволяє, — причина; null — гаразд («None» і порожньо — «немає»).
    /// </summary>
    internal static string? HotkeyError(string? text)
    {
        var s = (text ?? string.Empty).Trim();
        var key = Core.Hotkey.Parse(s);
        if (key.IsNone && s.Length > 0 && !s.Equals("None", StringComparison.OrdinalIgnoreCase))
            return $"«{s}» не розпізнано"; // журнал
        return key.Validate();
    }

    private static bool TryConvert(JsonElement value, PropertyInfo property, out object? result)
    {
        try
        {
            result = value.Deserialize(property.PropertyType, JsonOptions);
            return result is not null || !property.PropertyType.IsValueType;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            result = null;
            return false;
        }
    }

    /// <summary>
    /// Застосувати типові значення, які ще не застосовувались у цьому профілі. true — налаштування змінились
    /// і їх треба зберегти.
    /// </summary>
    public bool ApplyDefaults(AppSettings settings) => ApplyDefaults(settings, null);

    /// <summary>
    /// Те саме; у <paramref name="newlyApplied"/> — назви властивостей, застосованих саме зараз (S-08: так
    /// <c>defaults.StartWithWindows</c> доходить до реєстру, а не лише до settings.json).
    /// </summary>
    public bool ApplyDefaults(AppSettings settings, ICollection<string>? newlyApplied)
    {
        var applied = settings.AppliedPolicyDefaults ?? new List<string>();
        var tokens = new List<string>();
        bool changed = false;
        foreach (var (property, value) in _defaults.Values)
        {
            var token = property.Name + "=" + value.GetRawText();
            tokens.Add(token);
            if (applied.Contains(token, StringComparer.Ordinal) || _locked.ContainsKey(property.Name)) continue;
            if (TryConvert(value, property, out var converted))
            {
                property.SetValue(settings, Merge(property.GetValue(settings), converted));
                newlyApplied?.Add(property.Name);
            }
            changed = true;
        }
        // Прибраний адміністратором ключ забувається: якщо його повернуть, він застосується знову.
        if (changed || applied.Count != tokens.Count || !applied.All(tokens.Contains))
        {
            settings.AppliedPolicyDefaults = tokens;
            changed = true;
        }
        if (changed) settings.Sanitize();
        return changed;
    }

    /// <summary>Підставити заблоковані значення (кожного разу перед застосуванням налаштувань).</summary>
    public void Enforce(AppSettings settings)
    {
        if (_locked.Count == 0) return;
        foreach (var (property, value) in _locked.Values)
            if (TryConvert(value, property, out var converted))
                property.SetValue(settings, converted);
        settings.Sanitize();
    }

    /// <summary>Списки й словники з <c>defaults</c> доповнюють наявні, решта значень замінює.</summary>
    private static object? Merge(object? current, object? incoming)
    {
        switch (current, incoming)
        {
            case (List<string> mine, List<string> theirs):
                var list = new List<string>(mine);
                foreach (var item in theirs)
                    if (!list.Contains(item, StringComparer.OrdinalIgnoreCase)) list.Add(item);
                return list;
            case (Dictionary<string, string> mine, Dictionary<string, string> theirs):
                var dict = new Dictionary<string, string>(mine, StringComparer.OrdinalIgnoreCase);
                foreach (var (key, value) in theirs) dict.TryAdd(key, value);
                return dict;
            default:
                return incoming;
        }
    }
}
