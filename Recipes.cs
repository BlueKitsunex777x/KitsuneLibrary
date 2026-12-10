
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using static InvBaseItem;

public static class ModRecipes
{
    private static readonly List<Recipe> _modRecipes = [];
    private static RecipeManager _addedTo;
    private static System.Reflection.FieldInfo _matcherFI;
    
    public static List<(string[], string[])> ModRecipeReplacements = [];
    // ModRecipeReplacements["Charcoal"] = ["Bark", "Birch Bark", "Palm Bark", "Space Bark", "Lost Bark", "Dead Bark"];

    public static bool IsModRecipe(Recipe _recipe) => _recipe != null && _modRecipes.Contains(_recipe);

    #region FurnaceManager
    /// <summary>
    /// Returns the first instance of a Furnace category RecipeManager
    /// </summary>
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
                        if (item != null && item.name == "Energy") { L.Log($"FurnaceManager: found furnace by scene search (creative?) on '{recipeManager.name}'"); return recipeManager; }
                        break;
                    }
                L.Log($"FurnaceManager: first recipe was not a furnace recipe");
                break;
            }
        }
        return null;
    }
    #endregion

    #region Template
    /// <summary>
    /// Returns the first recipe in the RecipeManagers recipeList
    /// </summary>
    private static Recipe Template(RecipeManager recipeManager)
    {
        Recipe pick = recipeManager.recipeList[0];
        L.Log($"Template: {pick.name}");
        return pick;
    }
    #endregion

    #region AddFurnaceRecipe
    /// <summary>
    /// Creates a new Furnace recipe
    /// </summary>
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
                
                // result.count = CharcoalOutput;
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
            Refresh(_recipeName, _count);
            L.Info($"AddFurnaceRecipe: added the log -> {_recipeName} furnace recipe (copied layout of '{template.name}', {template.minutes} min)");
        }
        catch (Exception e) { L.Err($"AddFurnaceRecipe:", e); }
    }
    #endregion

    #region AddReplacementList
    /// <summary>Add a list where the first cell is the name of the input and the remaining cells are the available replacements for the input</summary>
    public static void AddReplacementList(string[] _names, string[] _list)
    {
        ModRecipeReplacements.Add((_names, _list));
    }
    #endregion

    #region Refresh
    /// <summary>
    /// Updates the recipe with the given name, with the changes requested
    /// </summary>
    public static void Refresh(string _recipeName = null, int _count = 0, bool _modEnabled = true)
    {
        L.Log($"Refresh: {_modRecipes.Count} recipe(s), hidden = {!_modEnabled}");
        foreach (Recipe recipe in _modRecipes)
        {
            recipe.hidden = !_modEnabled;
            if (recipe.result == null) { L.Log($"Refresh: No Recipes"); return; }
            L.Log($"Refresh: input: {recipe.ingredients[0,0].name} output: {recipe.result.name} count: {recipe.result.count} => {_count}");
            if (_count == 0) _count = recipe.result.count;
            if (recipe.name == _recipeName) recipe.result.count = _count;
            L.Log($"Refresh: {recipe.name} vs {_recipeName}");
        }
    }
    #endregion

    #region RecipePatch
    [HarmonyPatch(typeof(RecipeManager), nameof(RecipeManager.search), [typeof(Recipe)])]
    internal static class RecipePatch
    {
        private static bool _Asking;

        #region Postfix
        private static void Postfix(RecipeManager __instance, Recipe recipe, ref IRecipe __result)
        {
            if(__result != null || _Asking || recipe?.ingredients == null) { L.Log($"RecipePatch: {__result.name} {_Asking} {recipe?.ingredients != null}"); return; }

            try
            {
                bool swapped = false;
                string[] recipeNames = [];
                var grid = (InvGameItem[,])recipe.ingredients.Clone();

                for (int x = 0; x < grid.GetLength(0); x++)
                    for (int y = 0; y < grid.GetLength(1); y++)
                    {
                        InvGameItem item = grid[x, y];
                        if (item == null) continue;

                        foreach(var (_recipes, _items) in ModRecipeReplacements)
                        {
                            if (item.name == _items[0] || Array.IndexOf(_items, item.name) < 0) continue;

                            InvGameItem orig = InvDatabase.CreateItem(_items[0], 0, item.count);
                            if (orig == null) return;
                            L.Log($"RecipePatch: slot {x}, {y}: {item.count} x {item.name} treated as {orig.name}");

                            grid[x, y] = orig;
                            swapped = true;
                            recipeNames = _recipes;
                            break;
                        }
                    }

                if (!swapped) return;
                _Asking = true;

                Recipe found = (Recipe)__instance.search(new Recipe(grid));

                if (ModRecipes.IsModRecipe(found) || recipeNames.Contains(found.name)) { __result = found; L.Log($"RecipePatch: Input swapped"); }
                else L.Log($"RecipePatch: Swap failed '{found.name}' vs '{recipeNames}'");
            }
            catch (Exception e) { L.Err("RecipePatch: ", e); }
            finally { _Asking = false; }
        }
        #endregion
    }
    #endregion
}