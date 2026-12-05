using HarmonyLib;
using SE2Core;
using System.Collections.Immutable;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Media;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers;
using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Client.UI.Shared.UGC.Blueprint;
using Keen.Game2.Client.UI.HUD.Toolbar;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarTiles;
using Keen.Game2.Client.UI.TerminalScreen.GScreen;
using Keen.Game2.Client.UI.TerminalScreen.GScreen.CentralPanel;
using Keen.Game2.Client.UI.TerminalScreen.GScreen.LeftPanel;
using Keen.Game2.Client.UI.TerminalScreen.GScreen.RightPanel;
using Keen.Game2.Client.UI.TerminalScreen.Tiles.Controls;
using Keen.Game2.Simulation.GameSystems.Progression;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.GameSystems.Blueprints;
using Keen.Game2.Simulation.StreamedUI.Categories;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Definitions;
using Keen.VRage.Core.Render;
using Keen.VRage.Core.Services.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Filesystem.StorageManagers;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using Keen.VRage.Multiplayer.Sessions;
using Keen.VRage.Input;

namespace SE2BlockGroups.Game;

/// <summary>Build-screen hooks for the player's custom Group collection.</summary>
[FeatureDeclarations]
internal static class Hooks
{
    public static Feature GroupCategories = null!;
    private static FieldInfo? CategorySubcategoriesField;
    private static FieldInfo? BlockKindDefinitionField;
    private static PropertyInfo? TileDefinitionNameProperty;
    private static PropertyInfo? DefinitionGuidProperty;
    private static FieldInfo? SingleTileDetailTilesField;
    private static PropertyInfo? MultiToolToolsProperty;
    private static PropertyInfo? ToolTileIconProperty;
    private static PropertyInfo? ToolTileDescriptionProperty;
    private static MethodInfo? SetBlockKindsMethod;
    private static PropertyInfo? BlockKindNameProperty;
    private static PropertyInfo? BlockKindDescriptionProperty;
    private static MethodInfo? SetBlocksMethod;
    private static FieldInfo? ToolTileDefinitionField;
    private static PropertyInfo? BlockCompositionProperty;
    private static readonly Dictionary<CategoryModel, string> InjectedCategories = [];
    private static readonly ConditionalWeakTable<CategoriesPanelViewModel, List<CategoryModel>> CategoriesByViewModel = new();
    private static readonly ConditionalWeakTable<TileControl, object> UtilityIconSizingQueued = new();
    private static readonly ConditionalWeakTable<Control, object> BlueprintContextHandlers = new();
    private static readonly ConcurrentDictionary<string, ResourceHandle<GUIAsset>> BlueprintIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> BlueprintIconLoads = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, CustomToolGroupCycleData> CustomToolCycles = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, CustomBlockGroupCycleData> CustomBlockCycles = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, BlueprintGroupCycleData> CustomBlueprintCycles = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<BlueprintToolbarTile, BlueprintGroupCycleData> BlueprintTileCycles = new();
    private static PropertyInfo? BlueprintToolbarTileIdProperty;
    private static Dictionary<string, TileModel> _latestCatalog = new(StringComparer.OrdinalIgnoreCase);
    private static GScreenViewModel? _liveGScreenViewModel;
    private static readonly List<WeakReference<CategoriesPanelViewModel>> CategoryViewModels = [];
    private static readonly List<WeakReference<CategoriesPanel>> CategoryPanels = [];
    private static string? _activeFolderName;
    private static string? _activeGroupName;
    private static string? _viewingFolderName;
    private static string? _viewingGroupName;
    private static GroupStore? _groupStoreSnapshot;
    private static int _categoriesPanelLogged;
    private static int _categoriesLoadedLogged;
    private static int _plusIconAssignedLogged;
    private static int _gScreenTilePressLogged;
    private static int _blueprintWheelPathLogged;
    private static int _blueprintWheelMissLogged;
    private static int _customGroupDragLogged;
    private static int _customGroupDetailLogged;
    private static ICustomGroupTile? _pendingRightClickedGroup;
    private static bool _refreshingGroupCategories;

    public static void Declare()
    {
        GroupCategories = Feature.Define("Player custom Groups category", f =>
        {
            f.Postfix(typeof(CategoriesPanelViewModel), "GetAllCategories", typeof(Hooks), nameof(CategoriesLoaded));
            f.NeedMethod(typeof(CategoriesPanelViewModel), "GetAllCategories");
            CategorySubcategoriesField = f.NeedField(typeof(CategoryModel), "<Subcategories>k__BackingField");
            BlockCompositionProperty = f.NeedProperty(typeof(BlockTileModel), "Block");
            BlockKindDefinitionField = f.NeedField(typeof(BlockKindTileModel), "_definition");
            TileDefinitionNameProperty = f.NeedProperty(typeof(TileDefinition), "Name");
            DefinitionGuidProperty = typeof(Definition).GetProperty("Guid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            SingleTileDetailTilesField = f.NeedField(typeof(SingleTileDetailViewModel), "<Tiles>k__BackingField");
            MultiToolToolsProperty = f.NeedProperty(typeof(MultiToolTileDefinition), "Tools");
            ToolTileIconProperty = f.NeedProperty(typeof(ToolTileBaseDefinition), "Icon");
            ToolTileDescriptionProperty = f.NeedProperty(typeof(ToolTileBaseDefinition), "Description");
            SetBlockKindsMethod = f.NeedMethod(typeof(BlockGroupDefinition), "SetBlockKinds", new[] { typeof(ImmutableArray<BlockKindDefinition>) }) as MethodInfo;
            BlockKindNameProperty = f.NeedProperty(typeof(BlockKindDefinition), "Name");
            BlockKindDescriptionProperty = f.NeedProperty(typeof(BlockKindDefinition), "Description");
            SetBlocksMethod = f.NeedMethod(typeof(BlockKindDefinition), "SetBlocks", new[] { typeof(ImmutableArray<EntityCompositeDefinition>) }) as MethodInfo;
            ToolTileDefinitionField = f.NeedField(typeof(ToolTileModel), "_tile");
            f.Postfix(typeof(StyledElement), "OnDataContextChanged", typeof(Hooks), nameof(StyledElementDataContextChanged), args: [typeof(EventArgs)]);
            f.Postfix(typeof(CategoriesPanel), ".ctor", typeof(Hooks), nameof(CategoriesPanelCreated), allOverloads: true);
            f.Postfix(typeof(CategoriesPanelViewModel), ".ctor", typeof(Hooks), nameof(CategoriesViewModelCreated), allOverloads: true);
            f.Postfix(typeof(TileControl), "get_IsGroup", typeof(Hooks), nameof(TileControlIsGroup));
            // The center grid routes presses through GScreen.TilePressed. The game itself uses
            // PointerPressedEventArgs.GetCurrentPoint for this exact right-button check.
            f.Prefix(typeof(GScreen), "TilePressed", typeof(Hooks), nameof(GScreenTilePressed));
            f.Prefix(typeof(GScreen), "TileMoved", typeof(Hooks), nameof(GScreenTileMoved));
            f.Prefix(typeof(GScreen), "OnDrop", typeof(Hooks), nameof(GScreenOnDrop), args: [typeof(object), typeof(DragEventArgs)]);
            f.Prefix(typeof(GScreenViewModel), "OnPressed", typeof(Hooks), nameof(GScreenOnPressed));
            f.Prefix(typeof(GScreenViewModel), "OnSubTilePressed", typeof(Hooks), nameof(CustomGroupSubTilePressed));
            f.Postfix(typeof(GScreenViewModel), "GetTileDetail", typeof(Hooks), nameof(CustomGroupDetailCreated), args: [typeof(TileModel), typeof(bool)]);
            f.NeedMethod(typeof(ToolbarScreenViewModel), "SelectAdjacentTile", new[] { typeof(float), typeof(ControlActivation) });
            f.Prefix(typeof(ToolbarScreenViewModel), "SelectAdjacentTile", typeof(Hooks), nameof(CustomToolGroupWheel), args: [typeof(float), typeof(ControlActivation)]);
            f.Prefix(typeof(ToolbarScreenViewModel), "SelectAdjacentVariant", typeof(Hooks), nameof(CustomBlockGroupVariant), args: [typeof(float), typeof(ControlActivation)]);
            f.Postfix(typeof(ToolbarScreenViewModel), "RefreshVariantSegments", typeof(Hooks), nameof(CustomToolGroupSegments));
            f.Postfix(typeof(DefinitionManagerDefinitionSerializationContext), "TryLocateDefinition", typeof(Hooks), nameof(ResolvePersistedCustomGroupDefinition), args: [typeof(Guid), typeof(Type), typeof(Definition).MakeByRefType()]);
        });
    }

    private static void CategoriesLoaded(CategoriesPanelViewModel __instance, List<CategoryModel> __result)
    {
        GroupCategories.Run(() =>
        {
            if (Interlocked.Exchange(ref _categoriesLoadedLogged, 1) == 0)
                Log.Write($"Build category hook fired ({__result.Count} categories).");
            AddFolderCategories(__result, __instance);
            if (!CategoryViewModels.Any(w => w.TryGetTarget(out var existing) && ReferenceEquals(existing, __instance)))
                CategoryViewModels.Add(new WeakReference<CategoriesPanelViewModel>(__instance));
        });
    }

    private static void AddFolderCategories(IList<CategoryModel> categories, CategoriesPanelViewModel owner)
    {
        var owned = CategoriesByViewModel.GetOrCreateValue(owner);
        foreach (var old in owned)
        {
            InjectedCategories.Remove(old);
        }
        owned.Clear();

        var source = categories.FirstOrDefault(category => !InjectedCategories.ContainsKey(category));
        if (source is null) return;
        var store = GroupStore.Load();
        _groupStoreSnapshot = store;
        var catalog = BuildCatalogIndex(categories.Where(category => !InjectedCategories.ContainsKey(category)));
        _latestCatalog = catalog;
        var playerFolder = store.Folders[0];
        var category = MakeFolderCategory(playerFolder, source, catalog, PlayerCategoryLabel());
        if (category is null) return;
        categories.Insert(0, category);
        InjectedCategories.Add(category, playerFolder.Name);
        owned.Add(category);
    }

    private static Dictionary<string, TileModel> BuildCatalogIndex(IEnumerable<CategoryModel> categories)
    {
        var result = new Dictionary<string, TileModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in categories.SelectMany(category => category.Subcategories).SelectMany(subcategory => subcategory.Tiles))
            Add(tile);
        return result;

        void Add(TileModel tile)
        {
            if (TryGetMember(tile, out var item)) result.TryAdd(MemberKey(item.Kind, item.Id), tile);
            if (tile is BlockGroupTileModel group)
                foreach (var kind in group.BlockKinds) Add(kind);
            if (tile is BlockKindTileModel blockKind)
                foreach (var block in blockKind.Blocks) Add(block);
        }
    }

    private static CategoryModel? MakeFolderCategory(UserBlockFolder folder, CategoryModel source, IReadOnlyDictionary<string, TileModel> catalog, string displayName)
    {
        if (CategorySubcategoriesField is null) return null;
        var definitions = Keen.VRage.Library.Utils.Singleton<Keen.VRage.Library.Definitions.DefinitionManager>.Instance;
        var icons = definitions.GetConfiguration<Keen.Game2.Client.UI.Library.IconsConfiguration>();
        var addIcon = icons.LightPlusIcon;
        var backIcon = icons.ArrowLeftIcon;
        var emptyGroupIcon = definitions
            .GetConfiguration<GScreenConfiguration>().UnknownIcon;
        if (Interlocked.Exchange(ref _plusIconAssignedLogged, 1) == 0)
            Log.Write("Add Group tiles use the game's LightPlusIcon; empty custom Groups use GScreenConfiguration.UnknownIcon.");

        IEnumerable<TileModel> tiles;
        if (string.Equals(_viewingFolderName, folder.Name, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_viewingGroupName))
        {
            var group = folder.Groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, _viewingGroupName, StringComparison.OrdinalIgnoreCase));
            if (group is null)
            {
                _viewingGroupName = null;
                tiles = MakeFolderGroupTiles(folder, catalog, addIcon, emptyGroupIcon);
            }
            else
            {
                var members = (group.Type == "blueprint" ? [] : group.Items)
                    .Select(item => catalog.TryGetValue(MemberKey(item.Kind, item.Id), out var tile) ? tile : null)
                    .OfType<TileModel>()
                    .Distinct()
                    .ToList();
                members.Insert(0, new BackToGroupsTileModel(folder.Name, backIcon));
                if (group.Type == "blueprint")
                {
                    var entries = group.Blueprints ?? [];
                    QueueBlueprintIconLoads(folder.Name, entries);
                    members.AddRange(entries.Select(entry => new GroupBlueprintTileModel(folder.Name, group.Name, entry,
                        BlueprintIcons.TryGetValue(BlueprintKey(entry.Id, entry.UGCItemId, entry.ServiceName), out var blueprintIcon) ? blueprintIcon : addIcon)));
                }
                if (group.Type is null or "blueprint") members.Add(new AddBlueprintTileModel(folder.Name, group.Name, addIcon));
                tiles = members;
            }
        }
        else
        {
            tiles = MakeFolderGroupTiles(folder, catalog, addIcon, emptyGroupIcon);
        }

        var array = tiles.ToImmutableArray();
        if (array.Length == 0) return null;
        var name = LocKey.FromStringId(StringId.Get(displayName));
        var tooltip = LocKey.FromStringId(StringId.Get($"Custom groups in {folder.Name}"));
        var subcategory = new SubcategoryModel(name, tooltip, array);
        var category = new CategoryModel(name, tooltip, new[] { source });
        CategorySubcategoriesField.SetValue(category, ImmutableArray.Create(subcategory));
        return category;
    }

    private static IEnumerable<TileModel> MakeFolderGroupTiles(UserBlockFolder folder, IReadOnlyDictionary<string, TileModel> catalog, ResourceHandle<GUIAsset> addIcon, ResourceHandle<GUIAsset> emptyGroupIcon)
    {
        foreach (var group in folder.Groups)
        {
            var sourceMembers = group.Items.Select(item => catalog.TryGetValue(MemberKey(item.Kind, item.Id), out var tile) ? tile : null)
                .OfType<TileModel>().ToList();
            if (group.Type == "blueprint")
            {
                var entries = group.Blueprints ?? [];
                QueueBlueprintIconLoads(folder.Name, entries);
                sourceMembers.AddRange(entries.Select(entry => new GroupBlueprintTileModel(folder.Name, group.Name, entry,
                    BlueprintIcons.TryGetValue(BlueprintKey(entry.Id, entry.UGCItemId, entry.ServiceName), out var blueprintIcon) ? blueprintIcon : addIcon)));
            }
            var members = ExpandGroupMembers(sourceMembers);
            var firstMember = sourceMembers.FirstOrDefault();
            var icon = firstMember?.Icon ?? emptyGroupIcon;
            int itemCount = group.Items.Count + (group.Blueprints?.Count ?? 0);
            var toolbarFactory = MakeCustomGroupToolbarFactory(folder.Name, group, sourceMembers, catalog, icon, addIcon);
            // Only non-empty groups use the game's stacked/expandable group badge.
            bool isGroup = itemCount > 0;
            yield return new CustomGroupTileModel(folder.Name, group.Name, itemCount, isGroup, icon, members, toolbarFactory);
        }
        yield return new AddGroupTileModel(folder.Name, addIcon);
    }

    private static List<TileModel> ExpandGroupMembers(IEnumerable<TileModel> sourceMembers)
    {
        var result = new List<TileModel>();
        foreach (var member in sourceMembers)
        {
            switch (member)
            {
                case BlockGroupTileModel blockGroup:
                    result.AddRange(blockGroup.BlockKinds.SelectMany(kind => kind.Blocks));
                    break;
                case BlockKindTileModel blockKind:
                    result.AddRange(blockKind.Blocks);
                    break;
                default:
                    result.Add(member);
                    break;
            }
        }
        return result.Distinct().ToList();
    }

    private static bool IsBuiltInGroupTile(TileModel tile) => tile switch
    {
        BlockGroupTileModel group => group.BlockKinds.Length > 1 || group.BlockKinds.Any(kind => kind.Blocks.Length > 1),
        BlockKindTileModel kind => kind.Blocks.Length > 1,
        MultiToolTileModel smartTool => smartTool.MultiTool.Tools.Length > 1,
        _ => false
    };

    private static Func<ToolbarTile?>? MakeCustomGroupToolbarFactory(string folderName, UserBlockGroup group, List<TileModel> sourceMembers,
        IReadOnlyDictionary<string, TileModel> catalog, ResourceHandle<GUIAsset> icon, ResourceHandle<GUIAsset> addIcon)
    {
        int itemCount = group.Items.Count + (group.Blueprints?.Count ?? 0);
        if (itemCount > 0 && group.Type == "blueprint" && group.Blueprints is { Count: > 0 })
        {
            // SE2 currently has a native toolbar tile per blueprint, but no native
            // multi-blueprint cycling tile. Use the first saved blueprint as the
            // group's native toolbar representation so the custom group remains draggable.
            var entries = group.Blueprints.ToList();
            var cycle = CustomBlueprintCycles.TryGetValue(group.Id, out var existing)
                ? existing
                : CustomBlueprintCycles[group.Id] = new BlueprintGroupCycleData(entries, 0);
            cycle.Update(entries);
            return () =>
            {
                var blueprint = cycle.Current;
                var toolbarTile = new GroupBlueprintTileModel(folderName, group.Name, blueprint, addIcon).TryCreateToolbarTile();
                if (toolbarTile is BlueprintToolbarTile blueprintTile)
                {
                    try { BlueprintTileCycles.Add(blueprintTile, cycle); }
                    catch (ArgumentException) { }
                }
                return toolbarTile;
            };
        }
        if ((group.Blueprints?.Count ?? 0) > 0 || sourceMembers.Count != group.Items.Count)
            return null;

        bool hasBlocks = sourceMembers.Any(tile => tile is BlockTileModel or BlockKindTileModel or BlockGroupTileModel);
        bool hasTools = sourceMembers.Any(tile => tile is ToolTileModel or MultiToolTileModel);
        if (hasBlocks && hasTools || (!hasBlocks && !hasTools)) return null;

        if (hasBlocks)
        {
            var blocks = GetGroupBlockDefinitions(group, catalog);
            if (blocks.Count == 0) return null;
            CustomBlockCycles.TryGetValue(group.Id, out var previousCycle);
            var cycle = new CustomBlockGroupCycleData(blocks, previousCycle?.Current);
            CustomBlockCycles[group.Id] = cycle;
            var kinds = blocks.Select(block => CreateSyntheticBlockKind(group.Name, block)).ToList();
            var definition = CreateSyntheticBlockGroup(group.Name, kinds);
            if (Guid.TryParse(group.Id, out var groupId)) DefinitionGuidProperty?.SetValue(definition, groupId);
            return () => new BlockGroupToolbarTile
            {
                Icon = icon,
                BlockGroup = definition,
                LastSelectedBlock = cycle.Current
            };
        }

        var toolChoices = new List<CustomToolChoice>();
        foreach (var tile in sourceMembers)
        {
            switch (tile)
            {
                case ToolTileModel tool:
                    toolChoices.Add(new CustomToolChoice(ImmutableArray.Create(tool.ToolPrefab), tool.Icon));
                    break;
                case MultiToolTileModel smartTool:
                    toolChoices.Add(new CustomToolChoice(smartTool.MultiTool.Tools, smartTool.Icon));
                    break;
                default:
                    return null;
            }
        }
        var prefabs = toolChoices.SelectMany(choice => choice.Tools).Where(prefab => prefab is not null).DistinctBy(prefab => prefab.Guid).ToList();
        if (prefabs.Count == 0) return null;

        var multiTool = new MultiToolTileDefinition();
        MultiToolToolsProperty?.SetValue(multiTool, prefabs.ToImmutableArray());
        TileDefinitionNameProperty?.SetValue(multiTool, LocKey.FromStringId(StringId.Get(group.Name)));
        if (Guid.TryParse(group.Id, out var toolGroupId)) DefinitionGuidProperty?.SetValue(multiTool, toolGroupId);
        ToolTileDescriptionProperty?.SetValue(multiTool, LocKey.FromStringId(StringId.Get($"Custom tool group: {group.Name}")));
        ToolTileIconProperty?.SetValue(multiTool, icon);
        CustomToolCycles[group.Id] = new CustomToolGroupCycleData(toolChoices, prefabs);
        return () => new MultiToolToolbarTile { Icon = icon, MultiTool = multiTool };
    }

    private static void ResolvePersistedCustomGroupDefinition(DefinitionManagerDefinitionSerializationContext __instance,
        Guid id, Type hintType, ref Definition definition, ref bool __result)
    {
        if (__result) return;
        try
        {
            var group = GroupStore.Load().Folders.SelectMany(folder => folder.Groups)
                .FirstOrDefault(candidate => Guid.TryParse(candidate.Id, out var groupId) && groupId == id);
            if (group is null) return;

            Definition? resolved = group.Type switch
            {
                "block" => RebuildBlockGroupDefinition(group, id, __instance.DefinitionManager),
                "tool" => RebuildToolGroupDefinition(group, id, __instance.DefinitionManager),
                _ => null
            };
            if (resolved is null || !hintType.IsAssignableFrom(resolved.GetType())) return;
            definition = resolved;
            __result = true;
            Log.Write($"Resolved saved custom Group definition '{group.Name}' ({group.Type}) by stable ID {id}.");
        }
        catch (Exception ex)
        {
            Log.Write($"Saved custom Group definition lookup failed for {id}: {ex}");
        }
    }

    private static BlockGroupDefinition? RebuildBlockGroupDefinition(UserBlockGroup group, Guid id, DefinitionManager manager)
    {
        var blocks = new List<EntityCompositeDefinition>();
        var seen = new HashSet<Guid>();
        foreach (var item in group.Items)
        {
            if (!Guid.TryParse(item.Id, out var itemId) || !manager.TryGetDefinition(itemId, out var raw)) continue;
            switch (raw)
            {
                case EntityCompositeDefinition block:
                    Add(block);
                    break;
                case BlockKindDefinition kind:
                    foreach (var member in kind.Blocks) Add(member);
                    break;
                case BlockGroupDefinition blockGroup:
                    foreach (var member in blockGroup.BlockKinds.SelectMany(kind => kind.Blocks)) Add(member);
                    break;
            }
        }
        if (blocks.Count == 0) return null;

        var kinds = blocks.Select(block => CreateSyntheticBlockKind(group.Name, block)).ToList();
        var definition = CreateSyntheticBlockGroup(group.Name, kinds);
        DefinitionGuidProperty?.SetValue(definition, id);
        return definition;

        void Add(EntityCompositeDefinition block)
        {
            if (seen.Add(block.Guid)) blocks.Add(block);
        }
    }

    private static MultiToolTileDefinition? RebuildToolGroupDefinition(UserBlockGroup group, Guid id, DefinitionManager manager)
    {
        var prefabs = new List<PrefabDefinition>();
        object? icon = null;
        foreach (var item in group.Items)
        {
            if (!Guid.TryParse(item.Id, out var itemId) || !manager.TryGetDefinition(itemId, out var raw)) continue;
            switch (raw)
            {
                case ToolTileDefinition tool:
                    Add(tool.ToolPrefab);
                    icon ??= ToolTileIconProperty?.GetValue(tool);
                    break;
                case MultiToolTileDefinition smartTool:
                    foreach (var prefab in smartTool.Tools) Add(prefab);
                    icon ??= ToolTileIconProperty?.GetValue(smartTool);
                    break;
            }
        }
        if (prefabs.Count == 0) return null;

        var definition = new MultiToolTileDefinition();
        MultiToolToolsProperty?.SetValue(definition, prefabs.ToImmutableArray());
        TileDefinitionNameProperty?.SetValue(definition, LocKey.FromStringId(StringId.Get(group.Name)));
        ToolTileDescriptionProperty?.SetValue(definition, LocKey.FromStringId(StringId.Get($"Custom tool group: {group.Name}")));
        if (Guid.TryParse(group.Id, out var groupId)) DefinitionGuidProperty?.SetValue(definition, groupId);
        if (icon is not null) ToolTileIconProperty?.SetValue(definition, icon);
        return definition;

        void Add(PrefabDefinition? prefab)
        {
            if (prefab is not null && prefabs.All(existing => existing.Guid != prefab.Guid)) prefabs.Add(prefab);
        }
    }

    private static string ToolCycleKey(string groupName, IEnumerable<PrefabDefinition> tools) =>
        groupName + "|" + string.Join("|", tools.Select(tool => tool.Guid).OrderBy(guid => guid));

    private static bool CustomToolGroupWheel(ToolbarScreenViewModel __instance, float value)
    {
        if (Interlocked.Exchange(ref _blueprintWheelPathLogged, 1) == 0)
            Log.Write($"Toolbar wheel hook fired; selected tile view={__instance.Selection?.SelectedItem?.GetType().Name ?? "null"}.");
        if (__instance.Selection?.SelectedItem is BlueprintToolbarTileViewModel blueprintViewModel &&
            blueprintViewModel.Tile is BlueprintToolbarTile blueprintTile &&
            TryGetBlueprintCycle(blueprintTile, out var blueprintCycle) &&
            blueprintCycle.TryStep(value > 0f ? -1 : 1))
        {
            BlueprintToolbarTileIdProperty ??= typeof(BlueprintToolbarTile).GetProperty("BlueprintId", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var entry = blueprintCycle.Current;
            var nextId = MakeBlueprintId(entry);
            if (nextId is null) return false;
            BlueprintToolbarTileIdProperty?.SetValue(blueprintTile, nextId.Value);
            var blueprintIconKey = BlueprintKey(entry.Id, entry.UGCItemId, entry.ServiceName);
            if (BlueprintIcons.TryGetValue(blueprintIconKey, out var icon)) blueprintViewModel.Icon = icon;
            SetCustomGroupSegments(blueprintViewModel, blueprintCycle.Index, blueprintCycle.Count);
            if (blueprintViewModel.ToolbarHandler is { } blueprintHandler)
            {
                foreach (var handler in blueprintHandler.Entity.All<IToolbarHandler>())
                    if (handler.CanHandle(blueprintTile) && handler.TryHandle(blueprintTile, activateImmediately: true)) break;
            }
            Log.Write($"Cycled custom blueprint Group hotbar to '{entry.Name}' ({blueprintCycle.Index + 1}/{blueprintCycle.Count}).");
            return false;
        }

        if (__instance.Selection?.SelectedItem is BlockToolbarTileViewModel blockViewModel &&
            blockViewModel.BlockTile is BlockGroupToolbarTile blockTile &&
            CustomBlockCycles.TryGetValue(blockTile.BlockGroup.Guid.ToString("D"), out var blockCycle))
            return StepCustomBlockGroup(__instance, blockViewModel, blockTile, blockCycle, value, wrap: false);

        if (__instance.Selection?.SelectedItem is not ToolToolbarTileViewModel tileViewModel || tileViewModel.Tile is not MultiToolToolbarTile multiToolTile)
            return true;

        var definition = multiToolTile.MultiTool;
        var key = definition.Guid.ToString("D");
        if (!CustomToolCycles.TryGetValue(key, out var cycle) || !cycle.TryStep(value > 0f ? -1 : 1))
            return true;

        MultiToolToolsProperty?.SetValue(definition, cycle.GetOrderedTools());
        tileViewModel.Icon = cycle.Current.Icon;
        SetCustomGroupSegments(tileViewModel, cycle.Index, cycle.Count);
        var inputHandler = tileViewModel.ToolbarHandler;
        if (inputHandler is not null)
        {
            foreach (var handler in inputHandler.Entity.All<IToolbarHandler>())
            {
                if (handler.CanHandle(multiToolTile) && handler.TryHandle(multiToolTile, activateImmediately: true))
                    break;
            }
        }
        return false;
    }

    private static bool CustomBlockGroupVariant(ToolbarScreenViewModel __instance, float value)
    {
        if (__instance.Selection?.SelectedItem is not BlockToolbarTileViewModel viewModel ||
            viewModel.BlockTile is not BlockGroupToolbarTile tile ||
            !CustomBlockCycles.TryGetValue(tile.BlockGroup.Guid.ToString("D"), out var cycle)) return true;
        return StepCustomBlockGroup(__instance, viewModel, tile, cycle, value, wrap: true);
    }

    private static bool StepCustomBlockGroup(ToolbarScreenViewModel screen, BlockToolbarTileViewModel viewModel,
        BlockGroupToolbarTile tile, CustomBlockGroupCycleData cycle, float value, bool wrap)
    {
        int direction = value > 0f ? -1 : 1;
        cycle.Select(tile.LastSelectedBlock);
        if (!cycle.TryStep(direction, wrap))
        {
            if (!wrap)
            {
                string method = direction > 0 ? "SelectNextTile" : "SelectPreviousTile";
                typeof(ToolbarScreenViewModel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(screen, null);
            }
            return false;
        }

        tile.LastSelectedBlock = cycle.Current;
        SetCustomGroupSegments(viewModel, cycle.Index, cycle.Count);
        // The selected tile stays a native BlockGroupToolbarTile. The game observes
        // LastSelectedBlock and updates its existing block placer/equip path.
        return false;
    }

    private static async Task RefreshLinkedHotbarSlots(string folderName, string groupName)
    {
        try
        {
            var screen = _liveGScreenViewModel;
            if (screen is null) return;
            var store = GroupStore.Load();
            var group = store.FindGroup(folderName, groupName);
            if (group is null || !Guid.TryParse(group.Id, out var groupId)) return;

            var members = group.Items.Select(item => _latestCatalog.TryGetValue(MemberKey(item.Kind, item.Id), out var tile) ? tile : null)
                .OfType<TileModel>().Distinct().ToList();
            var defs = Keen.VRage.Library.Utils.Singleton<DefinitionManager>.Instance;
            var icons = defs.GetConfiguration<Keen.Game2.Client.UI.Library.IconsConfiguration>();
            var emptyIcon = defs.GetConfiguration<GScreenConfiguration>().UnknownIcon;
            var icon = members.FirstOrDefault()?.Icon ?? emptyIcon;
            var makeTile = MakeCustomGroupToolbarFactory(folderName, group, members, _latestCatalog, icon, icons.LightPlusIcon);
            var replacement = makeTile?.Invoke();

            var toolbar = screen.Toolbar;
            var field = typeof(ToolbarScreenViewModel).GetField("_toolbars", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(toolbar) is not IEnumerable allToolbars) return;
            int toolbarIndex = 0;
            foreach (var rawSlots in allToolbars)
            {
                if (rawSlots is not IEnumerable slots) { toolbarIndex++; continue; }
                int slotIndex = 0;
                foreach (var rawTile in slots)
                {
                    bool belongs = rawTile switch
                    {
                        BlockGroupToolbarTile block => block.BlockGroup.Guid == groupId,
                        MultiToolToolbarTile tool => tool.MultiTool.Guid == groupId,
                        _ => false
                    };
                    if (belongs)
                    {
                        if (rawTile is BlockGroupToolbarTile oldBlock && replacement is BlockGroupToolbarTile newBlock &&
                            oldBlock.LastSelectedBlock is { } oldSelection && newBlock.BlockGroup.BlockKinds
                                .SelectMany(kind => kind.Blocks).Any(block => block.Guid == oldSelection.Guid))
                        {
                            newBlock.LastSelectedBlock = oldSelection;
                            if (CustomBlockCycles.TryGetValue(groupId.ToString("D"), out var blockCycle)) blockCycle.Select(oldSelection);
                        }
                        var release = screen.Session.Get<IObservableReplication>().Release<ToolbarTile>(replacement);
                        await PlayerToolbarServerSessionComponent.RequestSetTile(screen.Session,
                            new ToolbarSelection(toolbarIndex, slotIndex), release);
                        Log.Write($"Refreshed custom Group '{groupName}' in hotbar {toolbarIndex + 1}, slot {slotIndex + 1} after its contents changed.");
                    }
                    slotIndex++;
                }
                toolbarIndex++;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Custom Group hotbar refresh failed safely for '{groupName}': {ex}");
        }
    }

    private static void CustomToolGroupSegments(ToolbarScreenViewModel __instance)
    {
        foreach (var tile in __instance.ToolbarTileViewModels)
        {
            if (tile is ToolToolbarTileViewModel toolView && toolView.Tile is MultiToolToolbarTile multi &&
                CustomToolCycles.TryGetValue(multi.MultiTool.Guid.ToString("D"), out var toolCycle))
                SetCustomGroupSegments(tile, toolCycle.Index, toolCycle.Count);
            else if (tile is BlockToolbarTileViewModel blockView && blockView.BlockTile is BlockGroupToolbarTile block &&
                     CustomBlockCycles.TryGetValue(block.BlockGroup.Guid.ToString("D"), out var blockCycle))
            {
                blockCycle.Select(blockView.BlockTile.LastSelectedBlock);
                SetCustomGroupSegments(tile, blockCycle.Index, blockCycle.Count);
            }
        }
    }

    private static void SetCustomGroupSegments(ToolbarTileViewModel tile, int selectedIndex, int count)
    {
        var segments = tile.VariantSegments;
        while (segments.Count > count) segments.RemoveAt(segments.Count - 1);
        while (segments.Count < count) segments.Add(new VariantSegmentViewModel());
        for (int i = 0; i < segments.Count; i++) segments[i].IsSelected = i == selectedIndex;
    }

    private static BlockKindDefinition CreateSyntheticBlockKind(string name, EntityCompositeDefinition block)
    {
        var definition = new BlockKindDefinition();
        BlockKindNameProperty?.SetValue(definition, LocKey.FromStringId(StringId.Get(name)));
        BlockKindDescriptionProperty?.SetValue(definition, LocKey.FromStringId(StringId.Get(name)));
        SetBlocksMethod?.Invoke(definition, [ImmutableArray.Create(block)]);
        return definition;
    }

    private static BlockGroupDefinition CreateSyntheticBlockGroup(string name, IEnumerable<BlockKindDefinition> kinds)
    {
        var definition = new BlockGroupDefinition();
        TileDefinitionNameProperty?.SetValue(definition, LocKey.FromStringId(StringId.Get(name)));
        SetBlockKindsMethod?.Invoke(definition, [kinds.Where(kind => kind.Blocks.Length > 0).ToImmutableArray()]);
        return definition;
    }

    private static void CustomGroupDetailCreated(TileModel tile, ref TileDetailViewModel __result)
    {
        if (tile is not ICustomGroupTile customGroup || __result is not SingleTileDetailViewModel detail) return;
        SingleTileDetailTilesField?.SetValue(detail, customGroup.DetailMembers.ToImmutableArray());
        detail.TileInfo = $"Custom Group · {customGroup.ItemCount} item(s) in {customGroup.FolderName}/{customGroup.GroupName}";
        if (Interlocked.Exchange(ref _customGroupDetailLogged, 1) == 0)
            Log.Write($"Custom Group detail panel uses '{customGroup.GroupName}' title and {customGroup.DetailMembers.Count} real member tile(s).");
    }

    private static bool CustomGroupSubTilePressed(GScreenViewModel __instance, TileModel clickedSubTile)
    {
        if (__instance.LastSelectedTileDetail?.Tile is ICustomGroupTile)
            return false;
        return true;
    }

    private static bool TryGetBlueprintCycle(BlueprintToolbarTile tile, out BlueprintGroupCycleData cycle)
    {
        if (BlueprintTileCycles.TryGetValue(tile, out cycle!)) return true;
        var current = tile.BlueprintId;
        var store = GroupStore.Load();
        foreach (var group in store.Folders.SelectMany(folder => folder.Groups).Where(group => group.Type == "blueprint" && group.Blueprints is { Count: > 1 }))
        {
            var entries = group.Blueprints!;
            int index = entries.FindIndex(entry =>
            {
                var candidate = MakeBlueprintId(entry);
                return candidate is not null && string.Equals(candidate.Value.Id.ToString(), current.Id.ToString(), StringComparison.OrdinalIgnoreCase);
            });
            if (index < 0) continue;
            cycle = CustomBlueprintCycles.TryGetValue(group.Id, out var existing)
                ? existing
                : CustomBlueprintCycles[group.Id] = new BlueprintGroupCycleData(entries, index);
            cycle.Update(entries);
            cycle.Select(index);
            BlueprintTileCycles.Add(tile, cycle);
            return true;
        }
        if (Interlocked.Exchange(ref _blueprintWheelMissLogged, 1) == 0)
            Log.Write($"No custom blueprint group matched selected hotbar blueprint ID '{current.Id}'.");
        cycle = null!;
        return false;
    }

    private static List<EntityCompositeDefinition> GetGroupBlockDefinitions(UserBlockGroup group, IReadOnlyDictionary<string, TileModel> catalog)
    {
        var blocks = new List<EntityCompositeDefinition>();
        var seen = new HashSet<Guid>();
        foreach (var item in group.Items)
        {
            if (!catalog.TryGetValue(MemberKey(item.Kind, item.Id), out var tile)) continue;
            switch (tile)
            {
                case BlockTileModel block when BlockCompositionProperty?.GetValue(block) is EntityCompositeDefinition definition:
                    AddBlock(definition);
                    break;
                case BlockKindTileModel blockKind:
                    AddBlocks(blockKind.Blocks);
                    break;
                case BlockGroupTileModel blockGroup:
                    foreach (var kind in blockGroup.BlockKinds) AddBlocks(kind.Blocks);
                    break;
            }
        }
        return blocks;

        void AddBlock(EntityCompositeDefinition definition)
        {
            if (seen.Add(definition.Guid)) blocks.Add(definition);
        }

        void AddBlocks(IEnumerable<BlockTileModel> variants)
        {
            foreach (var variant in variants)
                if (BlockCompositionProperty?.GetValue(variant) is EntityCompositeDefinition definition)
                    AddBlock(definition);
        }
    }

    private static void CategoriesViewModelCreated(CategoriesPanelViewModel __instance)
    {
        GroupCategories.Run(() =>
        {
            __instance.SelectedCategoryChanged += () => GroupCategories.Run(() => SetActiveFolder(__instance));
            if (!CategoryViewModels.Any(w => w.TryGetTarget(out var existing) && ReferenceEquals(existing, __instance)))
                CategoryViewModels.Add(new WeakReference<CategoriesPanelViewModel>(__instance));
            SetActiveFolder(__instance);
        });
    }

    private static void SetActiveFolder(CategoriesPanelViewModel viewModel)
    {
        if (_refreshingGroupCategories) return;
        if (viewModel.SelectedCategory is not null && InjectedCategories.TryGetValue(viewModel.SelectedCategory, out var folderName))
        {
            if (!string.Equals(_activeFolderName, folderName, StringComparison.OrdinalIgnoreCase))
                _activeGroupName = null;
            _activeFolderName = folderName;
            _viewingFolderName = folderName;
            var folder = (_groupStoreSnapshot ??= GroupStore.Load()).FindFolder(folderName);
            if (folder is null || folder.Groups.All(group => !string.Equals(group.Name, _viewingGroupName, StringComparison.OrdinalIgnoreCase)))
                _viewingGroupName = null;
        }
        else
        {
            _viewingFolderName = null;
            _viewingGroupName = null;
        }
    }

    private static string PlayerCategoryLabel() => "Player Custom Groups";

    private static void TileControlIsGroup(TileControl __instance, ref bool __result)
    {
        if (__instance.Tile is ICustomGroupTile customGroup)
            __result = customGroup.IsGroup;
        if (__instance.Tile is BackToGroupsTileModel or AddBlueprintTileModel)
            QueueUtilityTileIconSizing(__instance);
    }

    private static void QueueUtilityTileIconSizing(TileControl tile)
    {
        if (UtilityIconSizingQueued.TryGetValue(tile, out _)) return;
        UtilityIconSizingQueued.Add(tile, new object());
        Dispatcher.UIThread.Post(() =>
        {
            var images = tile.GetVisualDescendants().OfType<Image>().ToArray();
            if (images.Length == 0)
            {
                UtilityIconSizingQueued.Remove(tile);
                return;
            }
            ShrinkUtilityTileIcon(images);
        });
    }

    private static void ShrinkUtilityTileIcon(IEnumerable<Image> images)
    {
        foreach (var image in images)
        {
            image.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
            image.RenderTransform = new ScaleTransform(0.6, 0.6);
        }
    }

    private static void GScreenTileMoved(object? sender, PointerEventArgs pointerEventArgs)
    {
        if (sender is not TileControl control || control.Tile is not ICustomGroupTile customGroup) return;
        if (Interlocked.Exchange(ref _customGroupDragLogged, 1) != 0) return;
        Log.Write($"Custom Group drag movement observed: '{customGroup.GroupName}', interactable={control.Tile.IsInteractable}, dataContext={control.DataContext?.GetType().Name ?? "null"}, pointerOver={control.IsPointerOver}.");
    }

    private static bool GScreenOnDrop(object __instance, object? sender, DragEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_viewingFolderName) || string.IsNullOrWhiteSpace(_viewingGroupName)) return true;
        try
        {
            object? data = e.Data;
            var getInternal = data?.GetType().GetMethod("GetInternal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, types: [typeof(string)], modifiers: null);
            if (getInternal?.Invoke(data, ["TileModel"]) is not TileModel moving) return true;
            object? source = e.Source;
            var dataContext = source?.GetType().GetProperty("DataContext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(source);
            if (dataContext is not TileModel target || ReferenceEquals(moving, target)) return true;

            var store = GroupStore.Load();
            var group = store.FindGroup(_viewingFolderName, _viewingGroupName);
            if (group is null) return true;
            int targetIndex;
            if (moving is GroupBlueprintTileModel movingBlueprint && target is GroupBlueprintTileModel targetBlueprint)
            {
                targetIndex = group.Blueprints.FindIndex(item =>
                    string.Equals(item.Id, targetBlueprint.Entry.Id, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.UGCItemId, targetBlueprint.Entry.UGCItemId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.ServiceName, targetBlueprint.Entry.ServiceName, StringComparison.OrdinalIgnoreCase));
                if (targetIndex < 0) return true;
                if (!store.ReorderBlueprint(group, movingBlueprint.Entry, targetIndex)) return true;
            }
            else if (TryGetMember(moving, out var movingMember) && TryGetMember(target, out var targetMember))
            {
                targetIndex = group.Items.FindIndex(item => SameMember(item, targetMember));
                if (targetIndex < 0) return true;
                if (!store.ReorderItem(group, movingMember.Kind, movingMember.Id, targetIndex)) return true;
            }
            else return true;

            e.Handled = true;
            _groupStoreSnapshot = store;
            RefreshGroupCategories(_viewingFolderName, _viewingGroupName);
            Log.Write($"Reordered a tile inside custom Group '{group.Name}'.");
            _ = RefreshLinkedHotbarSlots(_viewingFolderName, _viewingGroupName);
            return false;
        }
        catch (Exception ex)
        {
            Log.Write($"Custom Group drop/reorder check failed safely: {ex.Message}");
            return true;
        }
    }

    private static bool GScreenTilePressed(GScreen __instance, object? sender, PointerPressedEventArgs e)
    {
        _liveGScreenViewModel = typeof(GScreen).GetField("_vm", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(__instance) as GScreenViewModel;
        if (sender is not TileControl control)
            return true;
        bool isRightClick = e.GetCurrentPoint(__instance).Properties.IsRightButtonPressed;
        if (Interlocked.Exchange(ref _gScreenTilePressLogged, 1) == 0)
            Log.Write($"GScreen center-tile hook fired (right-click={isRightClick}, tile='{control.Tile?.Name}', type={control.Tile?.GetType().Name}).");
        if (!isRightClick)
        {
            _pendingRightClickedGroup = null;
            return true;
        }
        if (control.Tile is ICustomGroupTile customGroup)
        {
            _pendingRightClickedGroup = customGroup;
            e.Handled = true;
            GroupCategories.Run(() => ShowCustomGroupMenu(control, customGroup));
            return false;
        }
        if (control.Tile is GroupBlueprintTileModel blueprint && !string.IsNullOrWhiteSpace(_viewingGroupName))
        {
            GroupCategories.Run(() => ShowRemoveBlueprintMenu(control, blueprint));
            e.Handled = true;
            return false;
        }
        // Our custom tiles are managed by OnPressed. Never let the game's tile handler
        // interpret a right click on them as a normal selection/placement action.
        if (control.Tile is BackToGroupsTileModel or AddGroupTileModel or AddBlueprintTileModel or GroupBlueprintTileModel)
        {
            e.Handled = true;
            return false;
        }
        if (control.Tile is null || !TryGetMember(control.Tile, out var member)) return true;

        e.Handled = true;
        GroupCategories.Run(() =>
        {
            if (!string.IsNullOrWhiteSpace(_viewingGroupName)) ShowRemoveMemberMenu(control, member);
            else ShowAddToGroupMenu(control, member, control.Tile);
        });
        return false;
    }

    private static void ShowAddToGroupMenu(TileControl source, UserGroupItem member, TileModel sourceTile)
    {
        var store = GroupStore.Load();
        var menu = new ContextMenu { Placement = Avalonia.Controls.PlacementMode.Pointer };
        var folder = store.Folders[0];
        if (folder.Groups.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "Click the center plus tile in Player Custom Groups to create a Group", IsEnabled = false });
        }
        else
        {
            var builtInMembers = sourceTile switch
            {
                BlockGroupTileModel builtInGroup => builtInGroup.BlockKinds.SelectMany(kind => kind.Blocks)
                    .Select(block => TryGetMember(block, out var item) ? item : null).OfType<UserGroupItem>().ToList(),
                BlockKindTileModel builtInKind => builtInKind.Blocks
                    .Select(block => TryGetMember(block, out var item) ? item : null).OfType<UserGroupItem>().ToList(),
                _ => null
            };
            if (builtInMembers is null)
            {
                var add = new MenuItem { Header = "Add to custom group" };
                AddDirectGroupChoices(add, member, folder, menu);
                menu.Items.Add(add);
            }
            else if (builtInMembers.Count == 0)
                menu.Items.Add(new MenuItem { Header = "This group contains no individual blocks", IsEnabled = false });
            else
            {
                var individual = new MenuItem { Header = $"Add an individual block from '{member.Name}'" };
                foreach (var candidate in builtInMembers)
                {
                    var blockChoice = new MenuItem { Header = candidate.Name };
                    AddDirectGroupChoices(blockChoice, candidate, folder, menu);
                    individual.Items.Add(blockChoice);
                }
                menu.Items.Add(individual);
            }
        }
        menu.Open(source);
        Log.Write($"Opened add-to-Group menu for '{member.Name}' ({folder.Groups.Count} custom Groups; source={sourceTile.GetType().Name}).");
    }

    private static void AddDirectGroupChoices(MenuItem parent, UserGroupItem member, UserBlockFolder folder, ContextMenu menu)
    {
        string memberType = MemberType(member.Kind);
        foreach (var group in folder.Groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            string folderName = folder.Name;
            string groupName = group.Name;
            bool compatible = group.Type is null || string.Equals(group.Type, memberType, StringComparison.Ordinal);
            var choice = new MenuItem { Header = groupName, IsEnabled = compatible };
            choice.Click += (_, _) =>
            {
                menu.Close();
                Log.Write($"Selected add '{member.Name}' to '{folderName}/{groupName}'.");
                AddMemberToGroup(member, folderName, groupName);
            };
            parent.Items.Add(choice);
        }
    }

    private static void AddGroupTargets(MenuItem parent, UserGroupItem member, GroupStore store, ContextMenu menu)
    {
        var targetRoot = new MenuItem { Header = PlayerCategoryLabel() };
        var folder = store.Folders[0];
        string memberType = MemberType(member.Kind);
        foreach (var group in folder.Groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            string folderName = folder.Name;
            string groupName = group.Name;
            bool compatible = group.Type is null || string.Equals(group.Type, memberType, StringComparison.Ordinal);
            var groupChoice = new MenuItem { Header = groupName, IsEnabled = compatible };
            groupChoice.Click += (_, _) =>
            {
                menu.Close();
                AddMemberToGroup(member, folderName, groupName);
            };
            targetRoot.Items.Add(groupChoice);
        }
        parent.Items.Add(targetRoot);
    }

    private static void ShowRemoveMemberMenu(TileControl source, UserGroupItem member)
    {
        string? folderName = _viewingFolderName;
        string? groupName = _viewingGroupName;
        var menu = new ContextMenu { Placement = Avalonia.Controls.PlacementMode.Pointer };
        if (folderName is null || groupName is null)
        {
            menu.Items.Add(new MenuItem { Header = "No custom Group selected", IsEnabled = false });
        }
        else
        {
            var remove = new MenuItem { Header = $"Remove '{member.Name}' from {groupName}" };
            remove.Click += (_, _) =>
            {
                var store = GroupStore.Load();
                var group = store.FindGroup(folderName, groupName);
                if (group is null || !group.Items.Any(item => SameMember(item, member))) return;
                store.RemoveItem(group, member.Kind, member.Id);
                _groupStoreSnapshot = store;
                RefreshGroupCategories(folderName, groupName);
                _ = RefreshLinkedHotbarSlots(folderName, groupName);
            };
            menu.Items.Add(remove);
        }
        menu.Open(source);
    }

    private static void ShowRemoveBlueprintMenu(TileControl source, GroupBlueprintTileModel blueprint)
    {
        var menu = new ContextMenu { Placement = Avalonia.Controls.PlacementMode.Pointer };
        var remove = new MenuItem { Header = $"Remove '{blueprint.Entry.Name}' from {blueprint.GroupName}" };
        remove.Click += (_, _) => RemoveGroupBlueprint(blueprint);
        menu.Items.Add(remove);
        menu.Open(source);
    }

    private static bool GScreenOnPressed(GScreenViewModel __instance, TileModel clickedTile)
    {
        var rightClickedGroup = _pendingRightClickedGroup;
        _pendingRightClickedGroup = null;
        if (rightClickedGroup is not null && ReferenceEquals(clickedTile, rightClickedGroup))
        {
            Log.Write($"Suppressed GScreenViewModel.OnPressed selection for right-clicked Group '{rightClickedGroup.GroupName}'.");
            return false;
        }
        if (clickedTile is BackToGroupsTileModel backTile)
        {
            _activeFolderName = _viewingFolderName = backTile.FolderName;
            _activeGroupName = null;
            _viewingGroupName = null;
            __instance.LastHoveredTileDetail = null;
            __instance.LastSelectedTileDetail = null;
            Dispatcher.UIThread.Post(() => GroupCategories.Run(() => RefreshGroupCategories(backTile.FolderName)));
            return false;
        }
        if (clickedTile is AddGroupTileModel addGroup)
        {
            _activeFolderName = addGroup.FolderName;
            _viewingFolderName = addGroup.FolderName;
            _viewingGroupName = null;
            if (FindLiveCategoryPanel() is { } panel)
                Dispatcher.UIThread.Post(() => _ = RunGroupDialogSafely(() => ShowCreateGroupDialog(panel, addGroup.FolderName)));
            return false;
        }
        if (clickedTile is AddBlueprintTileModel addBlueprint)
        {
            __instance.LastHoveredTileDetail = null;
            __instance.LastSelectedTileDetail = null;
            var anchor = FindLiveCategoryPanel();
            if (anchor is not null)
                _ = OpenBlueprintPickerForGroup(anchor, addBlueprint.FolderName, addBlueprint.GroupName);
            return false;
        }
        return true;
    }

    private static void OpenCustomGroup(string folderName, string groupName)
    {
        _activeFolderName = _viewingFolderName = folderName;
        _activeGroupName = _viewingGroupName = groupName;
        RefreshGroupCategories(folderName, groupName);
        Log.Write($"Opened custom Group '{groupName}' in '{folderName}' from its context menu.");
    }

    private static CategoriesPanel? FindLiveCategoryPanel()
    {
        for (int i = CategoryPanels.Count - 1; i >= 0; i--)
        {
            if (!CategoryPanels[i].TryGetTarget(out var panel))
            {
                CategoryPanels.RemoveAt(i);
                continue;
            }
            if (panel.GetVisualRoot() is not null) return panel;
        }
        return null;
    }

    private static IEnumerable<Visual> DescendantsAndSelf(Visual visual)
    {
        yield return visual;
        foreach (var child in visual.GetVisualChildren())
            foreach (var descendant in DescendantsAndSelf(child))
                yield return descendant;
    }

    private static async Task OpenBlueprintPickerForGroup(Control source, string folderName, string groupName)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Loading blueprints...", IsEnabled = false });
        menu.Open(source);
        try
        {
            var session = Sessions.Client ?? throw new InvalidOperationException("The client session is not available.");
            var blueprints = session.Get<IBlueprints>();
            var items = new List<BlueprintPickerItem>();
            await foreach (var blueprint in blueprints.EnumerateAllAsync(UGCEnumerationFlags.All))
            {
                var ugc = blueprint.Id.UGCItemId;
                string id = blueprint.Id.Id.ToString();
                string name = blueprint.Meta.BaseMetadata?.Title ?? id;
                if (string.IsNullOrWhiteSpace(name)) name = id;
                items.Add(new BlueprintPickerItem(id, ugc?.Id.ToString("D"), ugc?.ServiceName.ToString(), name));
            }
            Dispatcher.UIThread.Post(() =>
            {
                menu.Items.Clear();
                Log.Write($"Blueprint picker loaded {items.Count} entries for '{folderName}/{groupName}'.");
                if (items.Count == 0)
                {
                    menu.Items.Add(new MenuItem { Header = "No blueprints found", IsEnabled = false });
                    return;
                }
                foreach (var item in items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var choice = new MenuItem { Header = item.Name };
                    choice.Click += (_, _) =>
                    {
                        menu.Close();
                        AddBlueprintToGroup(folderName, groupName, item);
                    };
                    menu.Items.Add(choice);
                }
            });
        }
        catch (Exception ex)
        {
            Log.Write($"Blueprint picker failed: {ex}");
            Dispatcher.UIThread.Post(() =>
            {
                menu.Items.Clear();
                menu.Items.Add(new MenuItem { Header = "Could not load blueprints", IsEnabled = false });
            });
        }
    }

    private static void AddBlueprintToGroup(string folderName, string groupName, BlueprintPickerItem item)
    {
        var store = GroupStore.Load();
        var group = store.FindGroup(folderName, groupName);
        if (group is null) return;
        if (group.Type is not null && group.Type != "blueprint") return;
        store.AddBlueprint(group, item.Id, item.UGCItemId, item.ServiceName, item.Name);
        if (CustomBlueprintCycles.TryGetValue(group.Id, out var cycle)) cycle.Update(group.Blueprints ?? []);
        _groupStoreSnapshot = store;
        RefreshGroupCategories();
        _ = RefreshLinkedHotbarSlots(folderName, groupName);
    }

    private static string BlueprintKey(string id, string? ugcItemId, string? serviceName) =>
        $"{id}|{ugcItemId ?? ""}|{serviceName ?? ""}";

    private static void QueueBlueprintIconLoads(string folderName, IEnumerable<UserBlueprintEntry> entries)
    {
        foreach (var entry in entries)
        {
            string key = BlueprintKey(entry.Id, entry.UGCItemId, entry.ServiceName);
            if (BlueprintIcons.ContainsKey(key) || !BlueprintIconLoads.Add(key)) continue;
            _ = LoadBlueprintIconAsync(folderName, entry, key);
        }
    }

    private static async Task LoadBlueprintIconAsync(string folderName, UserBlueprintEntry entry, string key)
    {
        try
        {
            var session = Sessions.Client ?? throw new InvalidOperationException("The client session is not available.");
            var blueprints = session.Get<IBlueprints>();
            var id = MakeBlueprintId(entry);
            if (id is null) return;
            var blueprint = await blueprints.TryLoadAsync(id.Value, Singleton<FileSystem>.Instance.Lifetime);
            if (blueprint is null) return;
            var icon = await blueprint.LoadIconAsync(Singleton<FileSystem>.Instance.Lifetime);
            BlueprintIcons[key] = icon;
            Log.Write($"Loaded native icon for custom Group blueprint '{entry.Name}'.");
            Dispatcher.UIThread.Post(() => RefreshGroupCategories(folderName));
        }
        catch (Exception ex)
        {
            Log.Write($"Blueprint icon load failed for '{entry.Name}': {ex.Message}");
        }
        finally { BlueprintIconLoads.Remove(key); }
    }

    private static BlueprintId? MakeBlueprintId(UserBlueprintEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.UGCItemId) || string.IsNullOrWhiteSpace(entry.ServiceName))
            return new BlueprintId(StringId.Get(entry.Id));
        if (!Guid.TryParse(entry.UGCItemId, out var ugcGuid)) return null;
        return new BlueprintId(new ContainerId(entry.Id), new UGCItemId(ugcGuid, StringId.Get(entry.ServiceName)));
    }

    private static void ShowAddBlueprintContextMenu(Control source, BlueprintViewModel blueprint)
    {
        var store = GroupStore.Load();
        var folder = store.Folders[0];
        var id = blueprint.BlueprintID;
        var ugc = id.UGCItemId;
        string iconKey = BlueprintKey(id.Id.ToString(), ugc?.Id.ToString("D"), ugc?.ServiceName.ToString());
        if (!BlueprintIcons.ContainsKey(iconKey) && BlueprintIconLoads.Add(iconKey))
            _ = CacheBlueprintIconAsync(blueprint.Model, iconKey);
        var item = new BlueprintPickerItem(id.Id.ToString(), ugc?.Id.ToString("D"), ugc?.ServiceName.ToString(), blueprint.Name.EvaluateText());
        var menu = new ContextMenu { Placement = Avalonia.Controls.PlacementMode.Pointer };
        var root = new MenuItem { Header = "Add blueprint to custom group" };
        int compatibleCount = 0;
        foreach (var group in folder.Groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (group.Type is not null && group.Type != "blueprint") continue;
            string folderName = folder.Name;
            string groupName = group.Name;
            var choice = new MenuItem { Header = groupName };
            choice.Click += (_, _) =>
            {
                menu.Close();
                AddBlueprintToGroup(folderName, groupName, item);
            };
            root.Items.Add(choice);
            compatibleCount++;
        }
        if (compatibleCount == 0)
            root.Items.Add(new MenuItem { Header = "Create a blueprint group first", IsEnabled = false });
        menu.Items.Add(root);
        menu.Open(source);
        Log.Write($"Opened add-blueprint menu for '{item.Name}' ({compatibleCount} compatible custom Groups).");
    }

    private static async Task CacheBlueprintIconAsync(Keen.Game2.Client.GameSystems.Blueprints.Blueprint blueprint, string key)
    {
        try
        {
            var icon = await blueprint.LoadIconAsync(Singleton<FileSystem>.Instance.Lifetime);
            BlueprintIcons[key] = icon;
            Dispatcher.UIThread.Post(() => RefreshGroupCategories());
        }
        catch (Exception ex) { Log.Write($"Blueprint icon cache failed: {ex.Message}"); }
        finally { BlueprintIconLoads.Remove(key); }
    }

    private static void RemoveGroupBlueprint(GroupBlueprintTileModel tile)
    {
        var store = GroupStore.Load();
        var group = store.FindGroup(tile.FolderName, tile.GroupName);
        if (group is null) return;
        store.RemoveBlueprint(group, tile.Entry);
        if (CustomBlueprintCycles.TryGetValue(group.Id, out var cycle)) cycle.Update(group.Blueprints ?? []);
        _groupStoreSnapshot = store;
        RefreshGroupCategories(tile.FolderName, tile.GroupName);
        _ = RefreshLinkedHotbarSlots(tile.FolderName, tile.GroupName);
    }

    private static void AddMemberToGroup(UserGroupItem member, string folderName, string groupName)
    {
        var store = GroupStore.Load();
        var group = store.FindGroup(folderName, groupName);
        if (group is null) return;
        if (group.Type is not null && !string.Equals(group.Type, MemberType(member.Kind), StringComparison.Ordinal))
        {
            Log.Write($"Rejected '{member.Name}' ({MemberType(member.Kind)}) for custom Group '{group.Name}' ({group.Type}); custom Groups are type-locked by their first member.");
            return;
        }
        store.AddItem(group, member.Kind, member.Id, member.Name);
        _groupStoreSnapshot = store;
        RefreshGroupCategories();
        _ = RefreshLinkedHotbarSlots(folderName, groupName);
        Log.Write($"Added {member.Kind} '{member.Name}' to '{folderName}/{groupName}'.");
    }

    private static bool TryGetMember(TileModel tile, out UserGroupItem member)
    {
        string? kind = null;
        Guid id = Guid.Empty;
        switch (tile)
        {
            case BlockTileModel block when BlockCompositionProperty?.GetValue(block) is EntityCompositeDefinition composition:
                kind = "block";
                id = composition.Guid;
                break;
            case BlockKindTileModel blockKind when BlockKindDefinitionField?.GetValue(blockKind) is BlockKindDefinition definition:
                kind = "blockKind";
                id = definition.Guid;
                break;
            case BlockGroupTileModel blockGroup:
                kind = "blockGroup";
                id = blockGroup.Definition.Guid;
                break;
            case ToolTileModel tool when ToolTileDefinitionField?.GetValue(tool) is ToolTileDefinition toolDefinition:
                kind = "tool";
                id = toolDefinition.Guid;
                break;
            case MultiToolTileModel multiTool:
                kind = "smartTool";
                id = multiTool.MultiTool.Guid;
                break;
        }
        if (kind is null || id == Guid.Empty)
        {
            member = null!;
            return false;
        }
        member = new UserGroupItem { Kind = kind, Id = id.ToString("D"), Name = tile.Name.ToString() };
        return true;
    }

    private static bool SameMember(UserGroupItem left, UserGroupItem right) =>
        string.Equals(left.Kind, right.Kind, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase);

    private static string MemberType(string kind) => kind switch
    {
        "tool" or "smartTool" => "tool",
        _ => "block"
    };

    private static string MemberKey(string kind, string id) => kind + "|" + id;

    private static void RefreshGroupCategories(string? selectFolder = null, string? selectGroup = null)
    {
        GroupCategories.Run(() =>
        {
            if (_refreshingGroupCategories) return;
            _refreshingGroupCategories = true;
            try
            {
                _groupStoreSnapshot = GroupStore.Load();
                for (int i = CategoryViewModels.Count - 1; i >= 0; i--)
                {
                    if (!CategoryViewModels[i].TryGetTarget(out var viewModel))
                    {
                        CategoryViewModels.RemoveAt(i);
                        continue;
                    }
                    string? oldFolder = null;
                    bool wasCustom = viewModel.SelectedCategory is not null && InjectedCategories.TryGetValue(viewModel.SelectedCategory, out oldFolder);
                    string? folderName = selectFolder ?? (wasCustom ? oldFolder : null);
                    foreach (var old in CategoriesByViewModel.GetOrCreateValue(viewModel).ToArray())
                    {
                        viewModel.Categories.Remove(old);
                        InjectedCategories.Remove(old);
                    }
                    CategoriesByViewModel.GetOrCreateValue(viewModel).Clear();

                    _viewingFolderName = folderName;
                    _viewingGroupName = selectFolder is null && wasCustom ? _viewingGroupName : selectGroup;
                    AddFolderCategories(viewModel.Categories, viewModel);
                    var replacement = folderName is null ? null : viewModel.Categories.FirstOrDefault(category =>
                        InjectedCategories.TryGetValue(category, out var name) && string.Equals(name, folderName, StringComparison.OrdinalIgnoreCase));
                    if (wasCustom || selectFolder is not null)
                        viewModel.SelectedCategory = replacement ?? viewModel.Categories.FirstOrDefault(category => !InjectedCategories.ContainsKey(category));
                }
            }
            finally { _refreshingGroupCategories = false; }
        });
    }

    private static void CategoriesPanelCreated(CategoriesPanel __instance)
    {
        TrackCategoryPanel(__instance);
        if (Interlocked.Exchange(ref _categoriesPanelLogged, 1) == 0)
            Log.Write($"Build category panel constructor fired; content type: {__instance.Content?.GetType().FullName ?? "null"}.");
    }

    private static void StyledElementDataContextChanged(StyledElement __instance, EventArgs e)
    {
        if (__instance is TileControl tileControl)
        {
            if (tileControl.DataContext is AddBlueprintTileModel)
                QueueUtilityTileIconSizing(tileControl);

            // GScreen's native Drop handler is attached at the root, but its center
            // tile panel does not accept drops. Enable custom-group member tiles as
            // drop targets so Avalonia routes tile-to-tile reorder drops to GScreen.
            if (!string.IsNullOrWhiteSpace(_viewingGroupName))
                DragDrop.SetAllowDrop(tileControl, true);
        }
        if (__instance is Control control && control.DataContext is BlueprintViewModel blueprint &&
            !BlueprintContextHandlers.TryGetValue(control, out _))
        {
            BlueprintContextHandlers.Add(control, new object());
            control.PointerPressed += (_, args) =>
            {
                if (!args.GetCurrentPoint(control).Properties.IsRightButtonPressed) return;
                args.Handled = true;
                GroupCategories.Run(() => ShowAddBlueprintContextMenu(control, blueprint));
            };
        }
        if (__instance is not CategoriesPanel panel) return;
        TrackCategoryPanel(panel);
        if (Interlocked.Exchange(ref _categoriesPanelLogged, 1) == 0)
            Log.Write("Build category panel found for group picker and dialogs.");
    }

    private static void TrackCategoryPanel(CategoriesPanel panel)
    {
        if (!CategoryPanels.Any(weak => weak.TryGetTarget(out var existing) && ReferenceEquals(existing, panel)))
            CategoryPanels.Add(new WeakReference<CategoriesPanel>(panel));
    }

    private static void ShowCustomGroupMenu(TileControl source, ICustomGroupTile group)
    {
        Log.Write($"Right-click matched custom Group tile '{group.GroupName}' ({group.GetType().Name}); opening its context menu.");
        var menu = new ContextMenu { Placement = Avalonia.Controls.PlacementMode.Pointer };
        var open = new MenuItem { Header = "Open Group" };
        open.Click += (_, _) =>
        {
            menu.Close();
            OpenCustomGroup(group.FolderName, group.GroupName);
        };
        var rename = new MenuItem { Header = "Rename Group" };
        rename.Click += (_, _) =>
        {
            menu.Close();
            _ = RunGroupDialogSafely(() => ShowRenameGroupDialog(source, group));
        };
        var delete = new MenuItem { Header = "Delete Group" };
        delete.Click += (_, _) =>
        {
            menu.Close();
            _ = RunGroupDialogSafely(() => ShowDeleteGroupConfirmation(source, group));
        };
        menu.Items.Add(open);
        menu.Items.Add(rename);
        menu.Items.Add(delete);
        menu.Open(source);
        Log.Write($"Custom Group context menu Open returned for '{group.GroupName}'.");
    }

    private static async Task ShowCreateGroupDialog(Control anchor, string folderName)
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner) return;
        var input = new TextBox { Watermark = "Group name", MinWidth = 280 };
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.Parse("#FF8F78")), Tag = "SE2BlockGroups.ErrorText" };
        var dialog = BuildGroupDialog("Create Group", input, error, "Create");
        var buttons = DialogButtons(dialog);
        bool created = false;
        buttons[0].Click += (_, _) => dialog.Close();
        buttons[1].Click += (_, _) =>
        {
            string name = input.Text?.Trim() ?? "";
            Log.Write($"Create Group confirmation clicked for '{name}'.");
            var store = GroupStore.Load();
            var folder = store.FindFolder(folderName);
            if (string.IsNullOrWhiteSpace(name) || folder is null || !store.AddGroup(folder, name))
            {
                error.Text = string.IsNullOrWhiteSpace(name) ? "Enter a Group name." : "That Group name is already in use.";
                return;
            }
            _groupStoreSnapshot = store;
            created = true;
            dialog.Close();
        };
        dialog.Opened += (_, _) => input.Focus();
        Log.Write($"Showing Create Group dialog (root={DialogRootType(dialog)}, owner={owner.GetType().Name}).");
        await dialog.ShowDialog(owner);
        if (!created) return;
        _activeFolderName = _viewingFolderName = folderName;
        _activeGroupName = null;
        _viewingGroupName = null;
        RefreshGroupCategories(folderName);
        Log.Write($"Created custom Group '{input.Text?.Trim()}' in '{folderName}' from the center plus tile.");
    }

    private static async Task ShowRenameGroupDialog(Control anchor, ICustomGroupTile tile)
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner) return;
        var input = new TextBox { Text = tile.GroupName, MinWidth = 280 };
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.Parse("#FF8F78")), Tag = "SE2BlockGroups.ErrorText" };
        var dialog = BuildGroupDialog("Rename Group", input, error, "Rename");
        var buttons = DialogButtons(dialog);
        bool renamed = false;
        buttons[0].Click += (_, _) => dialog.Close();
        buttons[1].Click += (_, _) =>
        {
            string name = input.Text?.Trim() ?? "";
            Log.Write($"Rename Group confirmation clicked for '{tile.GroupName}' -> '{name}'.");
            var store = GroupStore.Load();
            var folder = store.FindFolder(tile.FolderName);
            var group = folder is null ? null : store.FindGroup(folder.Name, tile.GroupName);
            if (string.IsNullOrWhiteSpace(name) || folder is null || group is null || !store.RenameGroup(folder, group, name))
            {
                error.Text = string.IsNullOrWhiteSpace(name) ? "Enter a Group name." : "That Group name is already in use.";
                return;
            }
            _groupStoreSnapshot = store;
            renamed = true;
            dialog.Close();
        };
        dialog.Opened += (_, _) => input.Focus();
        Log.Write($"Showing Rename Group dialog for '{tile.GroupName}' (root={DialogRootType(dialog)}, owner={owner.GetType().Name}).");
        await dialog.ShowDialog(owner);
        if (!renamed) return;
        string newName = input.Text?.Trim() ?? tile.GroupName;
        _activeFolderName = _viewingFolderName = tile.FolderName;
        _activeGroupName = newName;
        _viewingGroupName = null;
        RefreshGroupCategories(tile.FolderName);
        _ = RefreshLinkedHotbarSlots(tile.FolderName, newName);
        Log.Write($"Renamed custom Group '{tile.GroupName}' to '{newName}'.");
    }

    private static async Task ShowDeleteGroupConfirmation(Control anchor, ICustomGroupTile tile)
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner) return;
        var dialog = new Window
        {
            Title = "Delete Group",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#06232D")),
            Content = WrapDialogContent(new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(18),
                Children =
                {
                    new TextBlock { Text = $"Delete custom Group '{tile.GroupName}'?" },
                    new TextBlock { Text = "Its saved block and blueprint selections will be removed." },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children =
                        {
                            new Button { Content = "Cancel", IsCancel = true },
                            new Button { Content = "Delete", IsDefault = true }
                        }
                    }
                }
            }),
        };
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => ApplyGameDialogStyle(dialog));
        var buttons = DialogButtons(dialog);
        bool confirmed = false;
        buttons[0].Click += (_, _) =>
        {
            Log.Write($"Delete Group confirmation canceled for '{tile.GroupName}'.");
            dialog.Close();
        };
        buttons[1].Click += (_, _) =>
        {
            Log.Write($"Delete Group confirmation accepted for '{tile.GroupName}'.");
            confirmed = true;
            dialog.Close();
        };
        Log.Write($"Showing Delete Group confirmation for '{tile.GroupName}' (root={DialogRootType(dialog)}, owner={owner.GetType().Name}).");
        await dialog.ShowDialog(owner);
        if (!confirmed) return;

        var store = GroupStore.Load();
        var folder = store.FindFolder(tile.FolderName);
        var group = folder is null ? null : store.FindGroup(folder.Name, tile.GroupName);
        if (folder is null || group is null) return;
        store.RemoveGroup(folder, group);
        _groupStoreSnapshot = store;
        _activeFolderName = _viewingFolderName = folder.Name;
        _activeGroupName = _viewingGroupName = null;
        RefreshGroupCategories(folder.Name);
        Log.Write($"Deleted custom Group '{tile.GroupName}' after confirmation.");
    }

    private static Window BuildGroupDialog(string title, TextBox input, TextBlock error, string confirm)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#06232D")),
            Content = WrapDialogContent(new StackPanel
            {
                Spacing = 10,
                Margin = new Thickness(18),
                Children =
                {
                    new TextBlock { Text = title }, input, error,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children =
                        {
                            new Button { Content = "Cancel", IsCancel = true },
                            new Button { Content = confirm, IsDefault = true }
                        }
                    }
                }
            }),
        };
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => ApplyGameDialogStyle(dialog));
        return dialog;
    }

    private static UserControl WrapDialogContent(StackPanel content)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        return new UserControl { Content = root };
    }

    private static void ApplyGameDialogStyle(Window dialog)
    {
        var pale = new SolidColorBrush(Color.Parse("#C1D8E0"));
        var teal = new SolidColorBrush(Color.Parse("#06232D"));
        var deepTeal = new SolidColorBrush(Color.Parse("#001820"));
        var orange = new SolidColorBrush(Color.Parse("#E88B0B"));
        var outline = new SolidColorBrush(Color.Parse("#496A75"));

        var visuals = DescendantsAndSelf(dialog).ToArray();
        foreach (var visual in visuals)
        {
            switch (visual)
            {
                case TextBlock text when Equals(text.Tag, "SE2BlockGroups.ErrorText"):
                    break;
                case TextBlock text:
                    text.Foreground = pale;
                    if (text.Text == "Avalonia Dev Tools") text.Text = dialog.Title;
                    break;
                case TextBox input:
                    input.Background = deepTeal;
                    input.Foreground = pale;
                    input.BorderBrush = orange;
                    input.BorderThickness = new Thickness(1);
                    break;
                case Button button:
                    button.Background = deepTeal;
                    button.Foreground = pale;
                    button.BorderBrush = outline;
                    button.BorderThickness = new Thickness(1);
                    button.Padding = new Thickness(14, 7);
                    break;
                case UserControl userControl:
                    userControl.Background = teal;
                    break;
            }
        }

        foreach (var input in visuals.OfType<TextBox>())
        {
            input.ApplyTemplate();
            foreach (var border in DescendantsAndSelf(input).OfType<Border>())
            {
                border.BorderBrush = orange;
                border.BorderThickness = new Thickness(1);
            }
        }

        var systemBar = DescendantsAndSelf(dialog).FirstOrDefault(visual => visual.GetType().Name == "AvaloniaSystemBar");
        if (systemBar is null) return;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = systemBar.GetType();
        if (type.GetField("TitleBarBackground", flags)?.GetValue(systemBar) is DockPanel titleBar)
            titleBar.Background = teal;
        if (type.GetField("SystemChromeTitle", flags)?.GetValue(systemBar) is TextBlock title)
        {
            title.Text = dialog.Title;
            title.Foreground = pale;
        }
    }

    private static string DialogRootType(Window dialog) =>
        $"{dialog.Content?.GetType().Name}/{(dialog.Content as UserControl)?.Content?.GetType().Name ?? "null"}";

    private static Button[] DialogButtons(Window dialog) =>
        ((Grid)((UserControl)dialog.Content!).Content!).Children.OfType<StackPanel>().Single()
            .Children.OfType<StackPanel>().Last().Children.OfType<Button>().ToArray();

    private static async Task RunGroupDialogSafely(Func<Task> showDialog)
    {
        try { await showDialog(); }
        catch (Exception ex) { Log.Write($"Group management dialog failed: {ex}"); }
    }

    private sealed record BlueprintPickerItem(string Id, string? UGCItemId, string? ServiceName, string Name);

    /// <summary>Engine thread, 1 Hz (called by the plugin's pump).</summary>
    public static void Tick() { }
}

internal interface ICustomGroupTile
{
    string FolderName { get; }
    string GroupName { get; }
    int ItemCount { get; }
    bool IsGroup { get; }
    IReadOnlyList<TileModel> DetailMembers { get; }
}

internal sealed record CustomToolChoice(ImmutableArray<PrefabDefinition> Tools, ResourceHandle<GUIAsset> Icon);

internal sealed class CustomBlockGroupCycleData
{
    private readonly List<EntityCompositeDefinition> _blocks;
    private int _index;

    public EntityCompositeDefinition Current => _blocks[_index];
    public int Index => _index;
    public int Count => _blocks.Count;

    public CustomBlockGroupCycleData(IEnumerable<EntityCompositeDefinition> blocks, EntityCompositeDefinition? preferred)
    {
        _blocks = blocks.DistinctBy(block => block.Guid).ToList();
        if (_blocks.Count == 0) throw new ArgumentException("A custom block group needs at least one block.", nameof(blocks));
        Select(preferred);
    }

    public void Select(EntityCompositeDefinition? block)
    {
        if (block is null) return;
        int index = _blocks.FindIndex(candidate => candidate.Guid == block.Guid);
        if (index >= 0) _index = index;
    }

    public bool TryStep(int direction, bool wrap)
    {
        int next = _index + direction;
        if (wrap) next = (next + _blocks.Count) % _blocks.Count;
        else if (next < 0 || next >= _blocks.Count) return false;
        if (next == _index) return false;
        _index = next;
        return true;
    }
}

internal sealed class CustomToolGroupCycleData
{
    private readonly List<CustomToolChoice> _choices;
    private readonly List<PrefabDefinition> _allTools;
    private int _index;

    public CustomToolChoice Current => _choices[_index];
    public int Index => _index;
    public int Count => _choices.Count;

    public CustomToolGroupCycleData(IEnumerable<CustomToolChoice> choices, IEnumerable<PrefabDefinition> allTools)
    {
        _choices = choices.Where(choice => !choice.Tools.IsDefaultOrEmpty).ToList();
        _allTools = allTools.DistinctBy(tool => tool.Guid).ToList();
    }

    public bool TryStep(int direction)
    {
        int next = _index + direction;
        if (next < 0 || next >= _choices.Count) return false;
        _index = next;
        return true;
    }

    public ImmutableArray<PrefabDefinition> GetOrderedTools()
    {
        var ordered = new List<PrefabDefinition>();
        for (int offset = 0; offset < _choices.Count; offset++)
        {
            var choice = _choices[(_index + offset) % _choices.Count];
            foreach (var tool in choice.Tools)
                if (!ordered.Any(existing => existing.Guid == tool.Guid))
                    ordered.Add(tool);
        }
        foreach (var tool in _allTools)
            if (!ordered.Any(existing => existing.Guid == tool.Guid))
                ordered.Add(tool);
        return ordered.ToImmutableArray();
    }
}

internal sealed class BlueprintGroupCycleData
{
    private readonly List<UserBlueprintEntry> _entries = [];
    private int _index;

    public UserBlueprintEntry Current => _entries[_index];
    public int Index => _index;
    public int Count => _entries.Count;

    public BlueprintGroupCycleData(IEnumerable<UserBlueprintEntry> entries, int selectedIndex)
    {
        _entries.AddRange(entries);
        _index = _entries.Count == 0 ? 0 : Math.Clamp(selectedIndex, 0, _entries.Count - 1);
    }

    public void Update(IEnumerable<UserBlueprintEntry> entries)
    {
        var current = _entries.Count == 0 ? null : _entries[_index];
        var updated = entries.ToList();
        int nextIndex = current is null ? 0 : updated.FindIndex(entry =>
            string.Equals(entry.Id, current.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(entry.UGCItemId, current.UGCItemId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(entry.ServiceName, current.ServiceName, StringComparison.OrdinalIgnoreCase));
        _entries.Clear();
        _entries.AddRange(updated);
        _index = _entries.Count == 0 ? 0 : Math.Clamp(nextIndex >= 0 ? nextIndex : _index, 0, _entries.Count - 1);
    }

    public void Select(int index)
    {
        if (_entries.Count > 0) _index = Math.Clamp(index, 0, _entries.Count - 1);
    }

    public bool TryStep(int direction)
    {
        if (_entries.Count <= 1) return false;
        _index = (_index + direction + _entries.Count) % _entries.Count;
        return true;
    }
}

internal sealed class CustomGroupTileModel : TileModel, ICustomGroupTile
{
    public string FolderName { get; }
    public string GroupName { get; }
    public int ItemCount { get; }
    public bool IsGroup { get; }
    public IReadOnlyList<TileModel> DetailMembers { get; }
    public override bool IsInteractable => _toolbarFactory is not null;
    private readonly Func<ToolbarTile?>? _toolbarFactory;

    public CustomGroupTileModel(string folderName, string groupName, int itemCount, bool isGroup, ResourceHandle<GUIAsset> icon,
        IReadOnlyList<TileModel> detailMembers, Func<ToolbarTile?>? toolbarFactory)
    {
        FolderName = folderName;
        GroupName = groupName;
        ItemCount = itemCount;
        IsGroup = isGroup;
        DetailMembers = detailMembers;
        _toolbarFactory = toolbarFactory;
        Name = groupName;
        Description = $"{itemCount} item(s) in {folderName}/{groupName}";
        SearchNames = groupName;
        ContentType = TileContentType.BlockGroups;
        Icon = icon;
    }

    public override ToolbarTile? TryCreateToolbarTile()
    {
        var toolbarTile = _toolbarFactory?.Invoke();
        Log.Write($"Creating toolbar tile for custom Group '{GroupName}': items={ItemCount}, result={toolbarTile?.GetType().Name ?? "null"}.");
        return toolbarTile;
    }
}

internal sealed class AddGroupTileModel : TileModel
{
    public string FolderName { get; }

    public AddGroupTileModel(string folderName, ResourceHandle<GUIAsset> icon)
    {
        FolderName = folderName;
        Name = "Add Group";
        Description = $"Create a custom Group in {folderName}";
        SearchNames = "Add Group";
        ContentType = TileContentType.BlockGroups;
        Icon = icon;
    }

    public override ToolbarTile? TryCreateToolbarTile() => null;
    public override bool IsInteractable => false;
}

internal sealed class BackToGroupsTileModel : TileModel
{
    public string FolderName { get; }

    public BackToGroupsTileModel(string folderName, ResourceHandle<GUIAsset> icon)
    {
        FolderName = folderName;
        Name = "Back to Groups";
        Description = "Return to the custom Group list";
        SearchNames = "Back to Groups";
        ContentType = TileContentType.BlockGroups;
        Icon = icon;
    }

    public override ToolbarTile? TryCreateToolbarTile() => null;
    public override bool IsInteractable => false;
}

internal sealed class AddBlueprintTileModel : TileModel
{
    public string FolderName { get; }
    public string GroupName { get; }

    public AddBlueprintTileModel(string folderName, string groupName, ResourceHandle<GUIAsset> icon)
    {
        FolderName = folderName;
        GroupName = groupName;
        Name = "Add Blueprint";
        Description = $"Choose a blueprint to add to {folderName}/{groupName}";
        SearchNames = "Add Blueprint";
        ContentType = TileContentType.Blocks;
        Icon = icon;
    }

    public override ToolbarTile? TryCreateToolbarTile() => null;
    public override bool IsInteractable => false;
}

internal sealed class GroupBlueprintTileModel : TileModel
{
    public string FolderName { get; }
    public string GroupName { get; }
    public UserBlueprintEntry Entry { get; }
    public override bool IsInteractable => string.IsNullOrWhiteSpace(Entry.UGCItemId) ||
        string.IsNullOrWhiteSpace(Entry.ServiceName) || Guid.TryParse(Entry.UGCItemId, out _);

    public GroupBlueprintTileModel(string folderName, string groupName, UserBlueprintEntry entry, ResourceHandle<GUIAsset> icon)
    {
        FolderName = folderName;
        GroupName = groupName;
        Entry = entry;
        Name = entry.Name;
        Description = $"Blueprint in {folderName}/{groupName}";
        SearchNames = entry.Name;
        ContentType = TileContentType.Blocks;
        Icon = icon;
    }

    public override ToolbarTile? TryCreateToolbarTile()
    {
        BlueprintId id;
        if (string.IsNullOrWhiteSpace(Entry.UGCItemId) || string.IsNullOrWhiteSpace(Entry.ServiceName))
            id = new BlueprintId(StringId.Get(Entry.Id));
        else if (Guid.TryParse(Entry.UGCItemId, out var ugcGuid))
            id = new BlueprintId(new ContainerId(Entry.Id), new UGCItemId(ugcGuid, StringId.Get(Entry.ServiceName)));
        else
            return null;
        return new BlueprintToolbarTile(id);
    }
}


