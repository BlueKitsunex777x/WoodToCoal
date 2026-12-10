using System;
using System.Collections.Generic;
using BepInEx;
using Blocksters.Terrain.chunk;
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
    #region Settings
    public static bool Enabled = PlayerPrefs.GetInt("WoodToCharcoal_Enabled", 1) != 0;
    public static int CharcoalOutput = PlayerPrefs.GetInt("WoodToCharcoal_CharcoalOutput", 4);

    public static bool _savedEnabled = Enabled;
    // public static int _savedCharcoalOutput = CharcoalOutput;
    #endregion

    #region Internal State
    private bool _wasInWorld;
    private float _next;
    #endregion

    #region Awake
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
    #endregion

    #region Update
    private void Update()
    {
        // leaving a world is when saved changes can take over, the next one loads with them
        bool inWorld = BSWorld.InWorld;
        if (_wasInWorld && !inWorld) { ApplySaved(); }
        _wasInWorld = inWorld;

        // can't do it in Awake, the furnace recipes dont exist till you load a world and every world makes new ones.
        // so just check every 3 sec. unscaledTime so it still runs while paused
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 3f;
        ModRecipes.AddFurnaceRecipe("Charcoal", "Bark", "Charcoal", CharcoalOutput);
        ModRecipes.AddReplacementList(["Charcoal"], ["Bark", "Birch Bark", "Palm Bark", "Space Bark", "Lost Bark", "Dead Bark"]);
        ModRecipes.AddReplacementList(["Hand Torch", "GunPowder", "Fuel", "Engine"], ["Coal Ore", "Charcoal"]);
    }
    #endregion

    #region ApplySaved
    /// <summary>Applies any settings, that can't be applied while in a world, after leaving the world</summary>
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
    #endregion

    #region SET
    /// <summary>Sets the amount of Charcoal to output to 'value'</summary>
    private static void SetCharcoalOutput(int value)
    {
        L.Log($"SetCharcoalOutput: Setting CharcoalOutput = '{CharcoalOutput}' => '{value}'");
        CharcoalOutput = value;
        PlayerPrefs.SetInt("WoodToCharcoal_CharcoalOutput", value);
        PlayerPrefs.Save();
        ModRecipes.Refresh("Charcoal", CharcoalOutput);
        ApplySaved();
    }
    #endregion

    #region GIVE
    /// <summary>Gives 100 charcoal to someone in creative</summary>
    private static void Give()
    {
        if(!BSWorld.InWorld || TerrainLoader.Mode != WorldMode.Creative) { L.Info("Not in a creative world"); return; }

        bool flag = BSItems.Give("Charcoal", 100);
        L.Info($"Give ok? {flag}");
    }
    #endregion
}