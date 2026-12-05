using System.Text.Json;

namespace SE2BlockGroups;

/// <summary>Plugin-owned folders and groups. This data stays outside world saves.</summary>
internal sealed class GroupStore
{
    private const int CurrentSchemaVersion = 4;
    public const string PlayerCategoryName = "Player Custom Groups";
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2", "BlockGroups", "groups.json");

    public List<UserBlockFolder> Folders { get; set; } = [];
    public int SchemaVersion { get; set; }

    public GroupStore() { }

    public static GroupStore Load()
    {
        if (!File.Exists(FilePath))
        {
            var fresh = new GroupStore { SchemaVersion = CurrentSchemaVersion };
            fresh.NormalizeToPlayerCategory();
            return fresh;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            int version = document.RootElement.TryGetProperty("SchemaVersion", out var schema)
                ? schema.GetInt32()
                : 1;
            if (version >= CurrentSchemaVersion)
            {
                var loaded = JsonSerializer.Deserialize<GroupStore>(document.RootElement.GetRawText()) ?? new GroupStore();
                loaded.NormalizeToPlayerCategory();
                return loaded;
            }

            if (version == 3)
            {
                var prior = JsonSerializer.Deserialize<GroupStore>(document.RootElement.GetRawText()) ?? new GroupStore();
                string typeBackup = FilePath + $".before-group-types-v4-{DateTime.UtcNow:yyyyMMddHHmmss}.json";
                File.Copy(FilePath, typeBackup, overwrite: false);
                foreach (var group in prior.Folders.SelectMany(folder => folder.Groups ?? []))
                {
                    group.Id = Guid.NewGuid().ToString("D");
                    group.Type = InferType(group);
                }
                prior.SchemaVersion = CurrentSchemaVersion;
                prior.NormalizeToPlayerCategory();
                prior.Save();
                SE2Core.Log.Write($"Migrated group IDs and types to schema 4; preserved the prior file at {typeBackup}.");
                return prior;
            }

            var legacy = JsonSerializer.Deserialize<LegacyGroupStore>(document.RootElement.GetRawText()) ?? new LegacyGroupStore();
            var migrated = new GroupStore
            {
                SchemaVersion = CurrentSchemaVersion,
                Folders = legacy.Groups.Select(oldGroup => new UserBlockFolder
                {
                    Name = oldGroup.Name,
                    Groups =
                    [
                        new UserBlockGroup
                        {
                            Name = oldGroup.Name,
                            Type = oldGroup.Blueprints?.Count > 0 ? "blueprint" : oldGroup.Blocks?.Count > 0 ? "block" : null,
                            Items = (oldGroup.Blocks ?? []).Select(block => new UserGroupItem
                            {
                                Kind = "block",
                                Id = block.Guid,
                                Name = block.Name
                            }).ToList(),
                            Blueprints = oldGroup.Blueprints ?? []
                        }
                    ]
                }).ToList()
            };
            string backup = FilePath + $".before-folders-v2-{DateTime.UtcNow:yyyyMMddHHmmss}.json";
            File.Copy(FilePath, backup, overwrite: false);
            migrated.NormalizeToPlayerCategory();
            migrated.Save();
            SE2Core.Log.Write($"Migrated {legacy.Groups.Count} flat group(s) into the Player Custom Groups category and preserved the old file at {backup}.");
            return migrated;
        }
        catch (Exception ex)
        {
            SE2Core.Log.Write($"Folder/group data migration/load failed; preserving existing data: {ex.Message}");
            return new GroupStore
            {
                SchemaVersion = CurrentSchemaVersion,
                Folders = [new UserBlockFolder { Name = PlayerCategoryName }]
            };
        }
    }

    private void NormalizeToPlayerCategory()
    {
        var groups = Folders.SelectMany(folder => folder.Groups ?? []).ToList();
        var target = new UserBlockFolder { Name = PlayerCategoryName };
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool groupNamesChanged = false;
        foreach (var group in groups)
        {
            string originalName = string.IsNullOrWhiteSpace(group.Name) ? "New Group" : group.Name.Trim();
            string name = originalName;
            for (int suffix = 2; !usedNames.Add(name); suffix++)
                name = $"{originalName} ({suffix})";
            if (!string.Equals(group.Name, name, StringComparison.Ordinal)) groupNamesChanged = true;
            group.Name = name;
            target.Groups.Add(group);
        }

        bool alreadyNormalized = Folders.Count == 1 &&
            string.Equals(Folders[0].Name, PlayerCategoryName, StringComparison.Ordinal) &&
            Folders[0].Groups.Count == target.Groups.Count &&
            Folders[0].Groups.SequenceEqual(target.Groups) && !groupNamesChanged;
        if (alreadyNormalized && SchemaVersion == CurrentSchemaVersion) return;

        Folders = [target];
        SchemaVersion = CurrentSchemaVersion;
        Save();
    }

    public UserBlockFolder? FindFolder(string name) => Folders.FirstOrDefault(folder =>
        string.Equals(folder.Name, name, StringComparison.OrdinalIgnoreCase));

    public UserBlockGroup? FindGroup(string folderName, string groupName) =>
        FindFolder(folderName)?.Groups.FirstOrDefault(group =>
            string.Equals(group.Name, groupName, StringComparison.OrdinalIgnoreCase));

    public bool AddGroup(UserBlockFolder folder, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || folder.Groups.Any(group =>
            string.Equals(group.Name, name, StringComparison.OrdinalIgnoreCase))) return false;
        folder.Groups.Add(new UserBlockGroup { Id = Guid.NewGuid().ToString("D"), Name = name });
        Save();
        return true;
    }

    public bool RenameGroup(UserBlockFolder folder, UserBlockGroup group, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || folder.Groups.Any(other => other != group &&
            string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase))) return false;
        group.Name = name;
        Save();
        return true;
    }

    public void RemoveGroup(UserBlockFolder folder, UserBlockGroup group)
    {
        folder.Groups.Remove(group);
        Save();
    }

    public void AddItem(UserBlockGroup group, string kind, string id, string name)
    {
        var type = TypeForKind(kind);
        if (type is null || (group.Type is not null && !string.Equals(group.Type, type, StringComparison.Ordinal))) return;
        if (group.Items.Any(item => SameItem(item, kind, id))) return;
        group.Type ??= type;
        group.Items.Add(new UserGroupItem { Kind = kind, Id = id, Name = name });
        Save();
    }

    public void RemoveItem(UserBlockGroup group, string kind, string id)
    {
        group.Items.RemoveAll(item => SameItem(item, kind, id));
        ClearTypeIfEmpty(group);
        Save();
    }

    public bool ReorderItem(UserBlockGroup group, string kind, string id, int targetIndex)
    {
        int sourceIndex = group.Items.FindIndex(item => SameItem(item, kind, id));
        if (sourceIndex < 0 || targetIndex < 0 || targetIndex >= group.Items.Count || sourceIndex == targetIndex) return false;
        (group.Items[sourceIndex], group.Items[targetIndex]) = (group.Items[targetIndex], group.Items[sourceIndex]);
        Save();
        return true;
    }

    private static bool SameItem(UserGroupItem item, string kind, string id) =>
        string.Equals(item.Kind, kind, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase);

    public void AddBlueprint(UserBlockGroup group, string id, string? ugcItemId, string? serviceName, string name)
    {
        if (group.Type is not null && group.Type != "blueprint") return;
        group.Blueprints ??= [];
        if (group.Blueprints.Any(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.UGCItemId, ugcItemId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase))) return;
        group.Type ??= "blueprint";
        group.Blueprints.Add(new UserBlueprintEntry { Id = id, UGCItemId = ugcItemId, ServiceName = serviceName, Name = name });
        Save();
    }

    public void RemoveBlueprint(UserBlockGroup group, UserBlueprintEntry entry)
    {
        group.Blueprints ??= [];
        group.Blueprints.RemoveAll(item =>
            string.Equals(item.Id, entry.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.UGCItemId, entry.UGCItemId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.ServiceName, entry.ServiceName, StringComparison.OrdinalIgnoreCase));
        ClearTypeIfEmpty(group);
        Save();
    }

    public bool ReorderBlueprint(UserBlockGroup group, UserBlueprintEntry entry, int targetIndex)
    {
        group.Blueprints ??= [];
        int sourceIndex = group.Blueprints.FindIndex(item =>
            string.Equals(item.Id, entry.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.UGCItemId, entry.UGCItemId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.ServiceName, entry.ServiceName, StringComparison.OrdinalIgnoreCase));
        if (sourceIndex < 0 || targetIndex < 0 || targetIndex >= group.Blueprints.Count || sourceIndex == targetIndex) return false;
        (group.Blueprints[sourceIndex], group.Blueprints[targetIndex]) = (group.Blueprints[targetIndex], group.Blueprints[sourceIndex]);
        Save();
        return true;
    }

    private static void ClearTypeIfEmpty(UserBlockGroup group)
    {
        if (group.Items.Count == 0 && (group.Blueprints?.Count ?? 0) == 0) group.Type = null;
    }

    private static string? TypeForKind(string kind) => kind switch
    {
        "block" or "blockKind" or "blockGroup" => "block",
        "tool" or "smartTool" => "tool",
        _ => null
    };

    private static string? InferType(UserBlockGroup group)
    {
        if (group.Blueprints?.Count > 0) return "blueprint";
        return group.Items.FirstOrDefault() is { } item ? TypeForKind(item.Kind) : null;
    }

    public void Save()
    {
        try
        {
            SchemaVersion = CurrentSchemaVersion;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            SE2Core.Log.Write($"Folder/group data could not be saved: {ex.Message}");
        }
    }

    private sealed class LegacyGroupStore
    {
        public List<LegacyBlockGroup> Groups { get; set; } = [];
    }

    private sealed class LegacyBlockGroup
    {
        public string Name { get; set; } = "";
        public List<LegacyBlockEntry> Blocks { get; set; } = [];
        public List<UserBlueprintEntry>? Blueprints { get; set; } = [];
    }

    private sealed class LegacyBlockEntry
    {
        public string Guid { get; set; } = "";
        public string Name { get; set; } = "";
    }
}

internal sealed class UserBlockFolder
{
    public string Name { get; set; } = "";
    public List<UserBlockGroup> Groups { get; set; } = [];
}

internal sealed class UserBlockGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("D");
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public List<UserGroupItem> Items { get; set; } = [];
    public List<UserBlueprintEntry> Blueprints { get; set; } = [];
}

internal sealed class UserGroupItem
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

internal sealed class UserBlueprintEntry
{
    public string Id { get; set; } = "";
    public string? UGCItemId { get; set; }
    public string? ServiceName { get; set; }
    public string Name { get; set; } = "";
}
