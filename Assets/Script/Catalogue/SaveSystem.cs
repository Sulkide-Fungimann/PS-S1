using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class SaveSystem
{
    [Serializable]
    private sealed class SaveData
    {
        public int Version;
        public List<ItemState> Items;
        public string[] PodiumSlots;
        public int currentPodiumToModifiy;
        public string GardenSquishyId;
        public int currentScore;
        public int bestScore;
        public int lastEarnedTokens;
        public int currentToken;
        public PendingDraw Pending;
    }

    [Serializable]
    private sealed class ItemState
    {
        public string Id;
        public bool IsLocked = true;
        public bool IsFavorit;
        public int Quantity;
        // Champ facultatif du format 5. Les anciennes collections restent déjà vues.
        public bool IsNew;
    }

    [Serializable]
    private sealed class PendingDraw
    {
        public string DrawId;
        public string SquishyId;
        public int Price;
        public int Paid;
    }

    private static readonly Dictionary<string, ItemState> states =
        new Dictionary<string, ItemState>(StringComparer.Ordinal);

    private static SaveData data;
    private static bool loaded;
    private static bool canWrite = true;

    public static event Action Changed;
    public static string SaveFilePath => Path.Combine(Application.persistentDataPath, "Save.json");

    public static bool SaveGameResults(int score, int earnedTokens)
    {
        EnsureLoaded();
        if (earnedTokens < 0 || !CanCredit(earnedTokens)) return false;
        int previousScore = data.currentScore;
        int previousBest = data.bestScore;
        int previousEarned = data.lastEarnedTokens;
        int previousToken = data.currentToken;

        // Une seule écriture pour le résultat et le crédit, avant l'animation du pop-up.
        data.currentScore = Math.Max(0, score);
        data.bestScore = Math.Max(previousBest, data.currentScore);
        data.lastEarnedTokens = earnedTokens;
        data.currentToken += earnedTokens;
        if (!Save())
        {
            data.currentScore = previousScore;
            data.bestScore = previousBest;
            data.lastEarnedTokens = previousEarned;
            data.currentToken = previousToken;
            return false;
        }
        NotifyChanged();
        return true;
    }

    [Obsolete("Les balles ne sont plus utilisees. Utiliser SaveGameResults(score, earnedTokens).")]
    public static bool SaveGameResults(int score, int earnedTokens, int[] ignoredBallCounts)
        => SaveGameResults(score, earnedTokens);

    [Obsolete("Le shop est independant des balles de la partie.")]
    public static int[] CurrentBallCounts => Array.Empty<int>();

    public static bool ResetGameResults() => SaveGameResults(0, 0);

    public static bool AddTokens(int amount)
    {
        EnsureLoaded();
        if (amount < 0 || !CanCredit(amount)) return false;
        if (amount == 0) return true;
        data.currentToken += amount;
        if (!Save()) { data.currentToken -= amount; return false; }
        NotifyChanged();
        return true;
    }

    private static bool CanCredit(int amount)
    {
        return (long)data.currentToken + amount + (data.Pending?.Paid ?? 0) <= int.MaxValue;
    }

    public static bool TrySpendTokens(int amount)
    {
        EnsureLoaded();
        int reserved = data.Pending == null ? 0 : data.Pending.Price - data.Pending.Paid;
        if (amount <= 0 || amount > data.currentToken - reserved) return false;
        data.currentToken -= amount;
        if (!Save()) { data.currentToken += amount; return false; }
        NotifyChanged();
        return true;
    }

    // Une sauvegarde refusée à la lecture ne doit pas passer pour un solde vide.
    public static bool IsSaveAvailable
    {
        get { EnsureLoaded(); return canWrite; }
    }

    public static bool HasPendingShopDraw
    {
        get { EnsureLoaded(); return data.Pending != null; }
    }

    public static bool TryBeginShopDraw(Squishy squishy, int price, out string drawId)
    {
        drawId = null;
        EnsureLoaded();
        if (!canWrite || data.Pending != null || price < 1 || data.currentToken < price ||
            squishy == null || string.IsNullOrWhiteSpace(squishy.SaveId) ||
            GetSquishyCount(squishy) == int.MaxValue) return false;
        PendingDraw pending = new PendingDraw
        {
            DrawId = Guid.NewGuid().ToString("N"), SquishyId = squishy.SaveId,
            Price = price, Paid = 0
        };
        data.Pending = pending;
        if (!Save()) { data.Pending = null; return false; }
        drawId = pending.DrawId;
        NotifyChanged();
        return true;
    }

    public static bool TryInsertShopToken(string drawId, int expectedPaid)
    {
        EnsureLoaded();
        PendingDraw pending = data.Pending;
        if (pending == null || pending.DrawId != drawId || pending.Paid != expectedPaid ||
            pending.Paid >= pending.Price || data.currentToken < 1) return false;
        pending.Paid++;
        data.currentToken--;
        if (!Save()) { pending.Paid--; data.currentToken++; return false; }
        NotifyChanged();
        return true;
    }

    /// <summary>
    /// Achat de la boutique. Débit et ajout à la collection dans le même Save.json.
    /// Aucune réservation et aucune écriture supplémentaire pendant les animations.
    /// </summary>
    public static bool TryPurchaseShopDraw(Squishy squishy, int price)
    {
        EnsureLoaded();
        if (!canWrite || data.Pending != null || squishy == null ||
            price < 1 || data.currentToken < price) return false;

        return TryCommitShopReward(squishy.SaveId, price);
    }

    // Compatibilité avec les anciens appelants ayant déjà payé pièce par pièce.
    public static bool TryCompleteShopDraw(string drawId, Squishy squishy)
    {
        EnsureLoaded();
        PendingDraw pending = data.Pending;
        if (pending == null || pending.DrawId != drawId || pending.Paid != pending.Price ||
            squishy == null || pending.SquishyId != squishy.SaveId) return false;
        return TryCommitShopReward(pending.SquishyId, 0);
    }

    private static bool TryCommitShopReward(string squishyId, int amountToDebit)
    {
        if (string.IsNullOrWhiteSpace(squishyId)) return false;
        bool existed = states.TryGetValue(squishyId, out ItemState state);
        if (!existed)
        {
            state = new ItemState { Id = squishyId };
            states.Add(state.Id, state);
        }
        if (state.Quantity == int.MaxValue) return false;

        int previousBalance = data.currentToken;
        int previousQuantity = state.Quantity;
        bool previousLocked = state.IsLocked;
        bool previousNew = state.IsNew;
        PendingDraw previousPending = data.Pending;
        List<ItemState> previousItems = data.Items;

        data.currentToken -= amountToDebit;
        if (previousQuantity == 0) state.IsNew = true;
        state.Quantity++;
        state.IsLocked = false;
        data.Pending = null;
        if (!Save())
        {
            // Le fichier n'a pas été remplacé. Annule aussi les changements en mémoire.
            data.currentToken = previousBalance;
            state.Quantity = previousQuantity;
            state.IsLocked = previousLocked;
            state.IsNew = previousNew;
            data.Pending = previousPending;
            data.Items = previousItems;
            if (!existed) states.Remove(state.Id);
            return false;
        }
        NotifyChanged();
        return true;
    }

    public static bool TryCancelShopDraw(string drawId)
    {
        EnsureLoaded();
        PendingDraw pending = data.Pending;
        if (pending == null) return true;
        if (pending.DrawId != drawId) return false;
        data.currentToken += pending.Paid;
        data.Pending = null;
        if (!Save())
        {
            data.currentToken -= pending.Paid;
            data.Pending = pending;
            return false;
        }
        NotifyChanged();
        return true;
    }

    public static int GetSquishyCount(Squishy squishy)
        => squishy == null ? 0 : GetSquishyCount(squishy.SaveId);

    public static int GetSquishyCount(string id)
    {
        EnsureLoaded();
        return !string.IsNullOrWhiteSpace(id) && states.TryGetValue(id, out ItemState state)
            ? state.Quantity : 0;
    }

    // Ouvrir la vente suffit pour acquitter la pastille, même si on annule ensuite.
    public static bool MarkSquishySeen(Squishy squishy)
    {
        EnsureLoaded();
        if (!canWrite || squishy == null || string.IsNullOrWhiteSpace(squishy.SaveId)
            || !states.TryGetValue(squishy.SaveId, out ItemState state) || state.Quantity < 1)
            return false;

        return !state.IsNew || TryUpdateItem(state, state.Quantity, state.IsFavorit, false, 0);
    }

    // On compare à nouveau les valeurs affichées au joueur juste avant l'écriture.
    // Le montant crédité est toujours recalculé à partir du ScriptableObject.
    public static bool TrySellSquishy(Squishy squishy, int quantity, int expectedOwned,
        int expectedUnitPrice, out string error)
    {
        EnsureLoaded();
        error = null;
        if (!canWrite)
            error = "Sauvegarde indisponible. Vente annulée.";
        else if (squishy == null || string.IsNullOrWhiteSpace(squishy.SaveId)
            || !states.TryGetValue(squishy.SaveId, out ItemState state)
            || state.IsLocked || quantity < 1 || quantity > state.Quantity
            || state.Quantity != expectedOwned)
            error = "La quantité disponible a changé. Vérifie la vente.";
        else if (squishy.squishyTokenValue < 1 || squishy.squishyTokenValue != expectedUnitPrice)
            error = "Le prix a changé. Vérifie la vente.";
        else
        {
            long total = (long)quantity * squishy.squishyTokenValue;
            if (total > int.MaxValue || !CanCredit((int)total))
                error = "La vente dépasserait la limite de jetons.";
            else if (!TryUpdateItem(state, state.Quantity - quantity, state.IsFavorit, false, (int)total))
                error = "Écriture impossible. Aucun échange effectué.";
        }
        return error == null;
    }

    [Obsolete("La boutique utilise TryPurchaseShopDraw avant les animations.")]
    public static bool SaveLootReveal(Squishy squishy, int ignoredRemainingTokens)
    {
        EnsureLoaded();
        return data.Pending != null && TryCompleteShopDraw(data.Pending.DrawId, squishy);
    }

    public static int CurrentScore
    {
        get
        {
            EnsureLoaded();
            return data.currentScore;
        }
    }

    public static int BestScore
    {
        get { EnsureLoaded(); return data.bestScore; }
    }

    public static int LastEarnedTokens
    {
        get { EnsureLoaded(); return data.lastEarnedTokens; }
    }

    public static int CurrentToken
    {
        get
        {
            EnsureLoaded();
            return data.currentToken;
        }
    }

    public static int CurrentPodiumToModifiy
    {
        get
        {
            EnsureLoaded();
            return data.currentPodiumToModifiy;
        }
    }

    public static string GardenSquishyId
    {
        get
        {
            EnsureLoaded();
            return data.GardenSquishyId;
        }
    }

    public static Squishy GetGardenSquishy(IEnumerable<Squishy> catalogue)
    {
        string id = GardenSquishyId;
        if (catalogue == null || string.IsNullOrEmpty(id))
            return null;

        foreach (Squishy squishy in catalogue)
        {
            if (squishy != null && string.Equals(squishy.SaveId, id, StringComparison.Ordinal))
                return squishy;
        }

        return null;
    }

    public static bool SetGardenSquishy(Squishy squishy)
    {
        if (squishy == null || string.IsNullOrWhiteSpace(squishy.SaveId))
        {
            Debug.LogWarning("CatalogueSaveSystem : Squishy ou SaveId manquant pour le jardin.");
            return false;
        }

        return SaveGardenSquishyId(squishy.SaveId);
    }

    public static bool ResetGardenSquishy()
    {
        return SaveGardenSquishyId("");
    }

    private static bool SaveGardenSquishyId(string id)
    {
        EnsureLoaded();
        ItemState selected = null;
        if (!canWrite || (!string.IsNullOrEmpty(id)
            && (!states.TryGetValue(id, out selected) || selected.Quantity < 1)))
            return false;

        string previousId = data.GardenSquishyId;
        bool wasNew = selected != null && selected.IsNew;
        if (previousId == id && !wasNew) return true;

        // Le choix du jardin et la disparition de la pastille sont enregistrés ensemble.
        data.GardenSquishyId = id;
        if (selected != null) selected.IsNew = false;

        if (!Save())
        {
            data.GardenSquishyId = previousId;
            if (selected != null) selected.IsNew = wasNew;
            return false;
        }

        NotifyChanged();
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRuntime()
    {
        states.Clear();
        data = null;
        loaded = false;
        canWrite = true;
        Changed = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void InitializeSave() => EnsureLoaded();

    public static void EnsureLoaded()
    {
        if (loaded)
            return;

        loaded = true;
        data = CreateDefaultData();
        bool needsSave = false;

        try
        {
            if (File.Exists(SaveFilePath))
            {
                SaveData existing = JsonUtility.FromJson<SaveData>(File.ReadAllText(SaveFilePath));

                if (existing == null || (existing.Version < 1 || existing.Version > 5)
                    || existing.Items == null)
                    throw new FormatException("Format ou version de sauvegarde invalide.");

                foreach (ItemState state in existing.Items)
                {
                    if (state == null || string.IsNullOrWhiteSpace(state.Id)
                        || states.ContainsKey(state.Id))
                        throw new FormatException("Identifiant de sauvegarde absent ou duplique.");

                    int quantity = existing.Version < 5
                        ? (state.IsLocked ? 0 : 1) : Math.Max(0, state.Quantity);
                    if (state.Quantity != quantity || state.IsLocked != (quantity == 0)
                        || (quantity == 0 && (state.IsFavorit || state.IsNew))) needsSave = true;
                    state.Quantity = quantity;
                    state.IsLocked = quantity == 0;
                    if (state.IsLocked) state.IsFavorit = state.IsNew = false;
                    states.Add(state.Id, state);
                }

                if (existing.Version == 1)
                {
                    existing.PodiumSlots = new[] { "", "", "" };
                    existing.currentPodiumToModifiy = 1;
                    needsSave = true;
                }
                else if (existing.PodiumSlots == null || existing.PodiumSlots.Length != 3
                    || existing.currentPodiumToModifiy < 1 || existing.currentPodiumToModifiy > 3)
                {
                    throw new FormatException("Etat du podium invalide.");
                }

                for (int i = 0; i < 3; i++)
                {
                    if (existing.PodiumSlots[i] == null)
                    {
                        existing.PodiumSlots[i] = "";
                        needsSave = true;
                    }
                }

                if (existing.Version < 3 || existing.GardenSquishyId == null)
                {
                    existing.GardenSquishyId = "";
                    needsSave = true;
                }

                if (existing.Version < 5) needsSave = true;
                existing.currentScore = Math.Max(0, existing.currentScore);
                existing.currentToken = Math.Max(0, existing.currentToken);
                // Les anciens fichiers ne contiennent que le dernier score connu.
                if (existing.bestScore < existing.currentScore)
                {
                    existing.bestScore = existing.currentScore;
                    needsSave = true;
                }
                existing.lastEarnedTokens = Math.Max(0, existing.lastEarnedTokens);

                if (IsEmptyPending(existing.Pending))
                {
                    existing.Pending = null;
                }
                else
                {
                    PendingDraw pending = existing.Pending;
                    if (pending.Price < 1 || pending.Paid < 0 || pending.Paid > pending.Price ||
                        string.IsNullOrWhiteSpace(pending.DrawId) || string.IsNullOrWhiteSpace(pending.SquishyId) ||
                        (long)existing.currentToken + pending.Paid > int.MaxValue)
                        throw new FormatException("Tirage en attente invalide.");
                    existing.currentToken += pending.Paid;
                    existing.Pending = null;
                    needsSave = true;
                }
                existing.Version = 5;
                data = existing;
            }
            else
            {
                needsSave = true;
            }
        }
        catch (Exception exception) when (IsFileError(exception) || exception is FormatException)
        {
            states.Clear();
            data = CreateDefaultData();
            canWrite = false;
            Debug.LogError($"CatalogueSaveSystem : lecture impossible, fichier conserve sans modification. {exception.Message}");
        }

        if (needsSave && canWrite)
            Save();
    }

    public static void EnsureItems(IEnumerable<string> ids)
    {
        EnsureLoaded();
        bool added = false;

        foreach (string id in ids)
        {
            if (string.IsNullOrWhiteSpace(id) || states.ContainsKey(id))
                continue;

            states.Add(id, new ItemState { Id = id });
            added = true;
        }

        if (added)
            Save();
    }

    public static bool TryGetState(string id, out bool locked, out bool favorit)
        => TryGetState(id, out locked, out favorit, out _, out _);

    public static bool TryGetState(string id, out bool locked, out bool favorit,
        out int quantity, out bool isNew)
    {
        EnsureLoaded();
        locked = true;
        favorit = false;
        quantity = 0;
        isNew = false;

        if (string.IsNullOrWhiteSpace(id) || !states.TryGetValue(id, out ItemState state))
            return false;

        locked = state.IsLocked;
        favorit = state.IsFavorit;
        quantity = state.Quantity;
        isNew = state.IsNew;
        return true;
    }

    public static void SetState(string id, bool locked, bool favorit)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(id) || !states.TryGetValue(id, out ItemState state))
            return;

        int quantity = locked ? 0 : Math.Max(1, state.Quantity);
        TryUpdateItem(state, quantity, favorit, state.IsNew || state.Quantity == 0, 0);
    }

    // Une seule écriture pour le stock, le solde et les références au dernier exemplaire.
    // Les appels de cette méthode ont déjà validé la quantité et le crédit.
    private static bool TryUpdateItem(ItemState state, int quantity, bool favorit, bool isNew, int credit)
    {
        if (!canWrite) return false;
        int previousQuantity = state.Quantity;
        bool previousFavorit = state.IsFavorit;
        bool previousNew = state.IsNew;
        int previousBalance = data.currentToken;
        string previousGarden = data.GardenSquishyId;
        string[] previousPodium = data.PodiumSlots;

        state.Quantity = quantity;
        state.IsLocked = quantity == 0;
        state.IsFavorit = !state.IsLocked && favorit;
        state.IsNew = !state.IsLocked && isNew;
        data.currentToken += credit;
        if (state.IsLocked)
        {
            if (data.GardenSquishyId == state.Id) data.GardenSquishyId = "";
            data.PodiumSlots = (string[])previousPodium.Clone();
            for (int i = 0; i < data.PodiumSlots.Length; i++)
                if (data.PodiumSlots[i] == state.Id) data.PodiumSlots[i] = "";
        }

        if (!Save())
        {
            state.Quantity = previousQuantity;
            state.IsLocked = previousQuantity == 0;
            state.IsFavorit = previousFavorit;
            state.IsNew = previousNew;
            data.currentToken = previousBalance;
            data.GardenSquishyId = previousGarden;
            data.PodiumSlots = previousPodium;
            return false;
        }
        NotifyChanged();
        return true;
    }

    public static string GetPodiumSquishyId(int podiumNumber)
    {
        EnsureLoaded();
        return IsValidPodium(podiumNumber) ? data.PodiumSlots[podiumNumber - 1] : "";
    }

    public static void SetPodiumToModify(int podiumNumber)
    {
        EnsureLoaded();

        if (!IsValidPodium(podiumNumber))
        {
            Debug.LogWarning("CatalogueSaveSystem : le numero de podium doit etre 1, 2 ou 3.");
            return;
        }

        data.currentPodiumToModifiy = podiumNumber;
        Commit();
    }

    public static void SetCurrentPodiumToSquishy(string id)
    {
        EnsureLoaded();

        if (!TryGetState(id, out bool locked, out _) || locked)
            return;

        data.PodiumSlots[data.currentPodiumToModifiy - 1] = id;
        Commit();
    }

    public static void ResetPodiumSlot(int podiumNumber)
    {
        EnsureLoaded();

        if (!IsValidPodium(podiumNumber))
        {
            Debug.LogWarning("CatalogueSaveSystem : le numero de podium doit etre 1, 2 ou 3.");
            return;
        }

        data.PodiumSlots[podiumNumber - 1] = "";
        Commit();
    }

    public static void ResetPodiumState()
    {
        EnsureLoaded();
        data.PodiumSlots = new[] { "", "", "" };
        data.currentPodiumToModifiy = 1;
        Commit();
    }

    public static void ResetCatalogue(IEnumerable<string> ids)
    {
        EnsureLoaded();
        states.Clear();
        data.GardenSquishyId = "";
        data.PodiumSlots = new[] { "", "", "" };

        foreach (string id in ids)
        {
            if (!string.IsNullOrWhiteSpace(id) && !states.ContainsKey(id))
                states.Add(id, new ItemState { Id = id });
        }

        canWrite = true;
        Commit();
    }

    public static bool Save()
    {
        EnsureLoaded();

        if (!canWrite)
        {
            Debug.LogError("CatalogueSaveSystem : sauvegarde bloquee. Corrige le fichier puis relance le jeu, ou utilise ResetCatalogueSave pour le remplacer.");
            return false;
        }

        try
        {
            data.Version = 5;
            data.Items = new List<ItemState>(states.Values);
            data.Items.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            string path = SaveFilePath;
            string temporaryPath = path + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(temporaryPath, JsonUtility.ToJson(data, true));

            if (File.Exists(path))
                File.Replace(temporaryPath, path, null);
            else
                File.Move(temporaryPath, path);

            return true;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            Debug.LogError($"CatalogueSaveSystem : sauvegarde impossible : {exception.Message}");
            return false;
        }
    }

    private static void Commit()
    {
        if (Save()) NotifyChanged();
    }

    private static void NotifyChanged()
    {
        if (Changed == null) return;
        foreach (Action listener in Changed.GetInvocationList())
        {
            try { listener(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }

    private static bool IsEmptyPending(PendingDraw pending)
    {
        return pending == null ||
            (string.IsNullOrEmpty(pending.DrawId) &&
             string.IsNullOrEmpty(pending.SquishyId) &&
             pending.Price == 0 && pending.Paid == 0);
    }

    private static SaveData CreateDefaultData()
    {
        return new SaveData
        {
            Version = 5,
            Items = new List<ItemState>(),
            PodiumSlots = new[] { "", "", "" },
            currentPodiumToModifiy = 1,
            GardenSquishyId = ""
        };
    }

    private static bool IsValidPodium(int number)
    {
        return number >= 1 && number <= 3;
    }

    private static bool IsFileError(Exception exception)
    {
        return exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is NotSupportedException
            || exception is System.Security.SecurityException;
    }
}
