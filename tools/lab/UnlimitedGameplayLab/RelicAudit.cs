using System.Globalization;
using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace UnlimitedGameplayLab;

/// <summary>Writes canonical relic mechanics for Forge design review. Test-only; never shipped as an assembly.</summary>
internal static class RelicAudit
{
	private const BindingFlags DeclaredInstanceMethods = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
	private const BindingFlags DeclaredFields = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
	private const BindingFlags AllInstanceProperties = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	internal sealed class Entry
	{
		public required string Id { get; init; }
		public required string Type { get; init; }
		public required string Title { get; set; }
		public required string Description { get; set; }
		public required string Rarity { get; set; }
		public bool? IsStackable { get; set; }
		public List<DynamicVarEntry> DynamicVariables { get; } = [];
		public List<string> Methods { get; } = [];
		public List<FieldEntry> Fields { get; } = [];
		public List<string> SavedProperties { get; } = [];
		public List<string> Errors { get; } = [];
	}

	internal sealed class DynamicVarEntry
	{
		public required string Name { get; init; }
		public required string Type { get; init; }
		public required decimal BaseValue { get; init; }
	}

	internal sealed class FieldEntry
	{
		public required string Name { get; init; }
		public required string Type { get; init; }
		public required string Visibility { get; init; }
		public required bool IsStatic { get; init; }
		public required bool IsConstant { get; init; }
		public required bool IsReadOnly { get; init; }
		public bool HasSimpleValue { get; set; }
		public string? Value { get; set; }
	}

	/// <summary>Audits every registered relic except mocks and the deprecated placeholder.</summary>
	public static void Run()
	{
		if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ENDLESS_LAB_RELIC_AUDIT")))
		{
			return;
		}

		Write(ModelDb.AllRelics);
	}

	/// <summary>Audits the supplied canonical relics when ENDLESS_LAB_RELIC_AUDIT names an output file.</summary>
	public static void Write(IEnumerable<RelicModel> relics)
	{
		string? path = Environment.GetEnvironmentVariable("ENDLESS_LAB_RELIC_AUDIT");
		if (string.IsNullOrWhiteSpace(path))
		{
			return;
		}

		List<Entry> entries = [];
		foreach (RelicModel relic in relics)
		{
			try
			{
				if (relic is DeprecatedRelic || relic.IsMock)
				{
					continue;
				}

				entries.Add(Capture(relic));
			}
			catch (Exception ex)
			{
				entries.Add(FailedCapture(relic, ex));
			}
		}

		string? directory = Path.GetDirectoryName(path);
		if (!string.IsNullOrWhiteSpace(directory))
		{
			Directory.CreateDirectory(directory);
		}

		IEnumerable<Entry> ordered = entries.OrderBy(entry => entry.Id, StringComparer.Ordinal);
		File.WriteAllText(path, JsonSerializer.Serialize(ordered, new JsonSerializerOptions { WriteIndented = true }));
	}

	private static Entry Capture(RelicModel relic)
	{
		Type type = relic.GetType();
		Entry entry = new()
		{
			Id = SafeId(relic),
			Type = TypeName(type),
			Title = SafeId(relic),
			Description = SafeId(relic),
			Rarity = "Unknown"
		};

		Try(entry, "title", () => entry.Title = ReadLocalization(() => relic.Title, entry.Id));
		Try(entry, "description", () => entry.Description = ReadLocalization(() => relic.DynamicDescription, entry.Title));
		Try(entry, "rarity", () => entry.Rarity = relic.Rarity.ToString());
		Try(entry, "stackability", () => entry.IsStackable = relic.IsStackable);
		CaptureDynamicVariables(relic, entry);
		CaptureMethods(type, entry);
		CaptureFields(relic, type, entry);
		CaptureSavedProperties(type, entry);

		entry.DynamicVariables.Sort((left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
		entry.Methods.Sort(StringComparer.Ordinal);
		entry.Fields.Sort((left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
		entry.SavedProperties.Sort(StringComparer.Ordinal);
		return entry;
	}

	private static Entry FailedCapture(RelicModel relic, Exception ex)
	{
		string id = SafeId(relic);
		Entry entry = new()
		{
			Id = id,
			Type = TypeName(relic.GetType()),
			Title = id,
			Description = id,
			Rarity = "Unknown"
		};
		entry.Errors.Add($"relic: {Describe(ex)}");
		return entry;
	}

	private static void CaptureDynamicVariables(RelicModel relic, Entry entry)
	{
		Try(entry, "dynamic variable enumeration", () =>
		{
			foreach (var variable in relic.DynamicVars.Values)
			{
				Try(entry, $"dynamic variable {variable.Name}", () => entry.DynamicVariables.Add(new DynamicVarEntry
				{
					Name = variable.Name,
					Type = TypeName(variable.GetType()),
					BaseValue = variable.BaseValue
				}));
			}
		});
	}

	private static void CaptureMethods(Type type, Entry entry)
	{
		Try(entry, "method reflection", () =>
		{
			foreach (MethodInfo method in type.GetMethods(DeclaredInstanceMethods).Where(method => !IsPropertyOrEventAccessor(method)))
			{
				Try(entry, $"method {method.Name}", () => entry.Methods.Add(MethodSignature(method)));
			}
		});
	}

	private static void CaptureFields(RelicModel relic, Type type, Entry entry)
	{
		Try(entry, "field reflection", () =>
		{
			foreach (FieldInfo field in type.GetFields(DeclaredFields))
			{
				Try(entry, $"field {field.Name}", () =>
				{
					object? rawValue = field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(field.IsStatic ? null : relic);
					FieldEntry captured = new()
					{
						Name = field.Name,
						Type = TypeName(field.FieldType),
						Visibility = Visibility(field),
						IsStatic = field.IsStatic,
						IsConstant = field.IsLiteral,
						IsReadOnly = field.IsInitOnly
					};
					captured.HasSimpleValue = TryGetSimpleValue(rawValue, out string? value);
					captured.Value = value;
					entry.Fields.Add(captured);
				});
			}
		});
	}

	private static void CaptureSavedProperties(Type type, Entry entry)
	{
		Try(entry, "saved property reflection", () =>
		{
			foreach (PropertyInfo property in type.GetProperties(AllInstanceProperties))
			{
				Try(entry, $"saved property {property.Name}", () =>
				{
					if (property.GetCustomAttribute<SavedPropertyAttribute>(inherit: true) != null && !entry.SavedProperties.Contains(property.Name))
					{
						entry.SavedProperties.Add(property.Name);
					}
				});
			}
		});
	}

	private static string ReadLocalization(Func<LocString> getText, string fallback)
	{
		LocString text = getText();
		return text.Exists() ? text.GetRawText() : fallback;
	}

	private static string SafeId(RelicModel relic)
	{
		try
		{
			return relic.Id.Entry;
		}
		catch
		{
			return relic.GetType().Name;
		}
	}

	private static bool IsPropertyOrEventAccessor(MethodInfo method) =>
		method.IsSpecialName &&
		(method.Name.StartsWith("get_", StringComparison.Ordinal) ||
		 method.Name.StartsWith("set_", StringComparison.Ordinal) ||
		 method.Name.StartsWith("add_", StringComparison.Ordinal) ||
		 method.Name.StartsWith("remove_", StringComparison.Ordinal));

	private static string MethodSignature(MethodInfo method) =>
		$"{Visibility(method)} {TypeName(method.ReturnType)} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)))})";

	private static string Visibility(MethodBase method)
	{
		if (method.IsPublic) return "public";
		if (method.IsFamilyOrAssembly) return "protected internal";
		if (method.IsFamilyAndAssembly) return "private protected";
		if (method.IsFamily) return "protected";
		if (method.IsAssembly) return "internal";
		return "private";
	}

	private static string Visibility(FieldInfo field)
	{
		if (field.IsPublic) return "public";
		if (field.IsFamilyOrAssembly) return "protected internal";
		if (field.IsFamilyAndAssembly) return "private protected";
		if (field.IsFamily) return "protected";
		if (field.IsAssembly) return "internal";
		return "private";
	}

	private static bool TryGetSimpleValue(object? value, out string? text)
	{
		if (value == null)
		{
			text = null;
			return true;
		}

		Type type = value.GetType();
		if (type.IsEnum || value is ModelId || value is string or char or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal or DateTime)
		{
			text = value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) : value.ToString();
			return true;
		}

		text = null;
		return false;
	}

	private static string TypeName(Type type) => type.FullName ?? type.Name;

	private static void Try(Entry entry, string operation, Action action)
	{
		try
		{
			action();
		}
		catch (Exception ex)
		{
			entry.Errors.Add($"{operation}: {Describe(ex)}");
		}
	}

	private static string Describe(Exception ex) => $"{ex.GetType().Name}: {ex.Message}";
}
