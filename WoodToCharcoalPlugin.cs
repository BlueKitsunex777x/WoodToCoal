using System;
using System.Collections.Generic;
using BepInEx;
using BlockStoryCore;
using HarmonyLib;
using UnityEngine;

// Can smelt logs into charcoal
[BepInPlugin("com.BlueKitsunex777x.woodtocharcoal", "Wood To Charcoal", "1.0.0")]
// hard dependency on the toolbox; won't load without it
[BepInDependency(Core.Guid)]
[BepInDependency(KitsuneLibrary.Guid)]
public class WoodToCharcoalPlugin : BaseUnityPlugin
{
    public static bool Enabled = PlayerPrefs.GetInt("WoodToCharcoal_Enabled", 1) != 0;
    public static int CharcoalOutput = PlayerPrefs.GetInt("WoodToCharcoal_CharcoalOutput", 4);

    public static bool _savedEnabled = Enabled;
    // public static int _savedCharcoalOutput = CharcoalOutput;
    private bool _wasInWorld;
    private float _next;
    
    private void Awake()
    {
        // the BSMK check, keep it first. see BSMKCheck.cs
        if (!BSMKCheck.Passed(this)) return;

        try { new Harmony("com.BlueKitsunex777x.woodtocharcoal").PatchAll(); L.Info("loaded"); }
        catch (Exception e) { L.Err("PatchAll", e); }
        L.Log("patches in: AnyLogPatch (RecipeMatcher.search), DoubleSmeltFix (CraftingOutputSlotSpeedUp.OnComplete)");

        BSItems.WhenReady(() => Items.CreateItem("Charcoal", "Coal Ore", Art.Icon("charcoal")));
        
        ModRegistry.Register(new ModInfo
        {
            Name = "Wood To Charcoal",
            Description = "Can smelt logs into charcoal",
            GetEnabled = () => Enabled,
            SetEnabled = on =>
            {
                _savedEnabled = on;
                PlayerPrefs.SetInt("WoodToCharcoal_Enabled", on ? 1 : 0);
                PlayerPrefs.Save();
                ApplySaved();
                L.Info($"enabled = {on}");
            },
            Config = new ModConfig()
                .Stepper("Coal Output", 2, 10, () => CharcoalOutput, SetCharcoalOutput, 1, "Amount of charcoal you get from smelting wood in the furnace")
                .Button("Creative worlds", "Give Charcoal", Give, "Gives 100 Charcoal")
        });
        L.Log("added to the mods menu, now waiting for a world to load");
    }

    // Run on game update cycle, checking if player has just left a world
    private void Update()
    {
        // leaving a world is when saved changes can take over, the next one loads with them
        bool inWorld = BSWorld.InWorld;
        if (_wasInWorld && !inWorld) { ApplySaved(); }
        _wasInWorld = inWorld;

        // cant do it in Awake, the furnace recipes dont exist till you load a world and every world makes new ones.
        // so just check every 3 sec. unscaledTime so it still runs while paused
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 3f;
        ModRecipes.AddFurnaceRecipe("Charcoal", "Bark", "Charcoal", CharcoalOutput);
    }

    // Saves any edit made to mods config while in-game?
    private static void ApplySaved()
    {
        if (BSWorld.InWorld)
        {
            L.Info("saved, used from the next world load");
            return;
        }
        Enabled = _savedEnabled;
        // CharcoalOutput = _savedCharcoalOutput;
    }

    private static void SetCharcoalOutput(int value)
    {
        L.Log($"SetCharcoalOutput: Setting CharcoalOutput = '{CharcoalOutput}' => '{value}'");
        CharcoalOutput = value;
        PlayerPrefs.SetInt("WoodToCharcoal_CharcoalOutput", value);
        PlayerPrefs.Save();
        ModRecipes.Refresh("Charcoal", CharcoalOutput);
        ApplySaved();
    }

    private static void Give()
    {
        if(!BSWorld.InWorld) { L.Info("Not in a creative world"); return; }

        bool flag = BSItems.Give("Charcoal", 100);
        L.Info($"Give ok? {flag}");
    }

    internal static class ModRecipes
    {
        private static readonly List<Recipe> _modRecipes = [];
        private static RecipeManager _addedTo;
        private static System.Reflection.FieldInfo _matcherFI;
        
        public static readonly string[] Logs = ["Bark", "Birch Bark", "Palm Bark", "Space Bark", "Lost Bark", "Dead Bark"];

        public static bool IsModRecipe(Recipe _recipe) => _recipe != null && _modRecipes.Contains(_recipe);

        private static RecipeManager FurnaceManager()
        {
            try { RecipeManager manager = AchievementManager.FindRecipeManager(RecipeManager.Category.Furnace); if (manager != null) return manager; }
            catch (Exception e) { L.Log($"Achievement lookup threw ({e.Message}), trying the scene search"); }

            foreach (RecipeManager recipeManager in UnityEngine.Object.FindObjectsByType<RecipeManager>())
            {
                if (recipeManager.recipeList == null) continue;
                foreach (Recipe recipe in recipeManager.recipeList)
                {
                    if (recipe != null && recipe.ingredients != null && recipe.minutes > 0.0)
                        foreach (InvGameItem item in recipe.ingredients)
                        {
                            if (item != null && item.name == "Energy") { L.Log($"found furnace by scene search (creative?) on '{recipeManager.name}'"); return recipeManager; }
                            break;
                        }
                    L.Log($"first recipe was not a furnace recipe");
                    break;
                }
            }
            return null;
        }

        private static Recipe Template(RecipeManager recipeManager)
        {
            Recipe pick = recipeManager.recipeList[0];
            L.Log($"Template: {pick.name}");
            return pick;
        }

        public static void AddFurnaceRecipe(string _recipeName, string _input, string _output, int _count)
        {
            try
            {
                RecipeManager recipeManager = FurnaceManager();
                if (recipeManager == null || recipeManager.recipeList == null || recipeManager.recipeList.Count == 0) { L.Log($"AddFurnaceRecipe: There is nothing"); return; }
                if (recipeManager == _addedTo && !recipeManager.recipeList.Exists(recipe => recipe.name == _recipeName))
                {
                    L.Log($"AddFurnaceRecipe: Recipe '{_recipeName}' already exists, updating count => '{_count}'");
                    Refresh(_recipeName, _count);
                    return;
                }

                L.Log(recipeManager == _addedTo ? "AddFurnaceRecipe: mod recipe went missing, adding it again" : $"AddFurnaceRecipe: new furnace manager {recipeManager.name} with {recipeManager.recipeList.Count} recipes");
                Recipe template = Template(recipeManager);
                if (template == null) { L.Warn("AddFurnaceRecipe: no furnace recipe to copy the layout from yet"); return; }
                if (_matcherFI == null) _matcherFI = AccessTools.Field(typeof(RecipeManager), "matcher");
                object matcher = _matcherFI?.GetValue(recipeManager);
                L.Log(matcher != null ? "AddFurnaceRecipe: got the matcher (" + matcher.GetType().Name + ")" : "AddFurnaceRecipe: matcher is null, recipe wont smelt!");

                _modRecipes.Clear();
                InvGameItem input = InvDatabase.CreateItem(_input, 0, 1);
                InvGameItem result = InvDatabase.CreateItem(_output, 0, 1);
                L.Log($"AddFurnaceRecipe: item: input = {input?.name ?? "NULL"}, output = {result?.name ?? "NULL"}");
                
                if (input == null || input.baseItem == null || result == null) { L.Log($"AddFurnaceRecipe: item name is wrong, giving up"); return; }
                Recipe had = recipeManager.recipeList.Find(recipe => recipe != null && recipe.name == _recipeName);

                if (had != null) { _modRecipes.Add(had); L.Log($"AddFurnaceRecipe: recipe was already in the list, reusing it"); }
                else
                {
                    var grid = (InvGameItem[,])template.ingredients.Clone();
                    for (int x = 0; x < grid.GetLength(0); x++)
                        for (int y = 0; y < grid.GetLength(1); y++)
                            if (grid[x, y] != null && grid[x, y].name != "Energy") { L.Log($"AddFurnaceRecipe: slot {x}, {y}: {grid[x, y].name} -> {input.name}"); grid[x, y] = input; }
                            else if (grid[x, y] != null) L.Log($"AddFurnaceRecipe: slot {x}, {y}: fuel, left alone");
                    
                    result.count = CharcoalOutput;
                    var recipe = new Recipe(grid) { result = result, name = _recipeName, custom = true, minutes = template.minutes, };
                    recipe.result.count = _count;

                    recipeManager.recipeList.Add(recipe);
                    L.Log($"AddFurnaceRecipe: 1/3 added to recipeList");
                    if (recipeManager.categorized != null)
                    {
                        var category = result.baseItem.category;
                        if (!recipeManager.categorized.TryGetValue(category, out var list) || list == null) { list = []; recipeManager.categorized[category] = list; }
                        list.Add(recipe);
                        L.Log($"AddFurnaceRecipe: 2/3 added to categorized under {category}");
                    }
                    else L.Log("AddFurnaceRecipe: 2/3 skipped, no categorized on this manager");
                    var add = matcher?.GetType().GetMethod("Add");
                    add?.Invoke(matcher, [recipe]);
                    L.Log(add != null ? $"AddFurnaceRecipe: 3/3 added to the matcher" : $"3/3 Failed, no Add on the matcher");
                    _modRecipes.Add(recipe);
                }
                _addedTo = recipeManager;
                Refresh();
                L.Info($"AddFurnaceRecipe: added the log -> {_recipeName} furnace recipe (copied layout of '{template.name}', {template.minutes} min)");
            }
            catch (Exception e) { L.Err($"AddFurnaceRecipe:", e); }
        }

        public static void Refresh(string _recipeName = null, int _count = 0)
        {
            L.Log($"Refresh: {_modRecipes.Count} recipe(s), hidden = {!_savedEnabled}");
            foreach (Recipe recipe in _modRecipes)
            {
                recipe.hidden = !_savedEnabled;
                if (recipe.result == null) { L.Log($"Refresh: No Recipes"); return; }
                L.Log($"Refresh: input: {recipe.ingredients[0,0].name} output: {recipe.result.name} count: {recipe.result.count} => {_count}");
                if (_count == 0) _count = recipe.result.count;
                if (recipe.name == _recipeName) recipe.result.count = _count;
                L.Log($"Refresh: {recipe.name} vs {_recipeName}");
            }
        }
    }


    [HarmonyPatch(typeof(RecipeManager), nameof(RecipeManager.search), [typeof(Recipe)])]
    internal static class AnyLogPatch
    {
        private static bool _asking;

        private static void Postfix(RecipeManager __instance, Recipe recipe, ref IRecipe __result)
        {
            if(!WoodToCharcoalPlugin.Enabled) { L.Log($"AnyLogPatch: Mod is disabled"); return; }
            if(__result != null || _asking || !WoodToCharcoalPlugin.Enabled || recipe?.ingredients == null) return;

            try
            {
                var grid = (InvGameItem[,])recipe.ingredients.Clone();
                bool swapped = false;
                for (int x = 0; x < grid.GetLength(0); x++)
                    for (int y = 0; y < grid.GetLength(1); y++)
                    {
                        InvGameItem item = grid[x, y];
                        if (item == null || item.name == ModRecipes.Logs[0] || Array.IndexOf(ModRecipes.Logs, item.name) < 0) continue;
                        InvGameItem bark = InvDatabase.CreateItem(ModRecipes.Logs[0], 0, item.count);
                        if (bark == null) return;
                        L.Log($"AnyLogPatch: slot {x}, {y}: {item.count} x {item.name} treated as bark");
                        grid[x, y] = bark;
                        swapped = true;
                    }
                if (!swapped) return;
                _asking = true;
                Recipe found = (Recipe)__instance.search(new Recipe(grid));
                if (ModRecipes.IsModRecipe(found)) { __result = found; L.Log($"AnyLogPatch: log swap matched, smelting into charcoal"); }
                else L.Log($"AnyLogPatch: log swap didn't match ours ({found?.name ?? "nothing"}), left it");
            }
            catch (Exception e) { L.Err("AnyLogPatch: ", e); }
            finally { _asking = false; }
        }
    }
}