namespace EmoteVoice;

internal sealed record VoiceBankChoice(int RaceIndex, int Sex, int Number, int BaseId, bool Unverified)
{
    internal string Label => $"{VoiceBankCatalog.RaceNames[RaceIndex]} · {(Sex == 0 ? "Homme" : "Femme")} · Voix {Number}";
}

internal static class VoiceBankCatalog
{
    internal static readonly string[] RaceNames = ["Hyur (Hyurois)", "Hyur (Hyurgoth)", "Élézen", "Lalafell", "Miqo'te", "Roegadyn", "Ao Ra", "Hrothgar", "Viéra"];

    // Bank ordering from FFXIVVoicePackCreatorCD's racialVoiceList.
    // Roegadyn F and Hrothgar F are incomplete in that list: candidates only.
    private static readonly int[,] Bases = {
        {7301000, 7304000}, {7319000, 7322000}, {7313000, 7316000},
        {7307000, 7310000}, {7325000, 7328000}, {7331000, 7334000},
        {7337000, 7340000}, {17301000, 17304000}, {17307000, 17310000}
    };

    // Character creation voice IDs, in displayed order (CharaMakeType, both tribes).
    private static readonly int[][] NativeIds = [
        [1,2,33,3,4,35,5,6,37,7,8,39], [9,10,90,11,12,92,13,14,94,15,16,96],
        [49,50,81,51,52,83,53,54,85,55,56,87], [57,58,89,59,60,91,61,62,93,63,64,95],
        [33,34,49,35,36,51,37,38,53,39,40,55], [41,42,74,43,44,76,45,46,78,47,48,80],
        [17,18,65,19,20,67,21,22,69,23,24,71], [25,26,41,27,28,43,29,30,45,31,32,47],
        [65,66,1,67,68,3,69,70,5,71,72,7], [73,74,26,75,76,28,77,78,30,79,80,32],
        [81,82,49,83,84,51,85,86,53,87,88,55], [89,90,57,91,92,59,93,94,61,95,96,63],
        [97,98,99,100,101,102,103,104,105,106,107,108], [109,110,111,112,113,114,115,116,117,118,119,120],
        [121,122,123,124,125,126,127,128,129,130,131,132], [133,134,135,136,137,138,139,140,141,142,143,144],
        [145,146,147,148,149,150,151,152,153,154,155,156], [157,158,159,160,161,162,163,164,165,166,167,168]
    ];

    internal static VoiceBankChoice? Get(int raceIndex, int sex, int number)
    {
        if (raceIndex < 0 || raceIndex >= RaceNames.Length || sex is < 0 or > 1 || number is < 1 or > 12) return null;
        return ByBank[CalculateBank(raceIndex, sex, number)];
    }

    private static int CalculateBank(int raceIndex, int sex, int number)
    {
        int n = number - 1;
        return Bases[raceIndex, sex] + n / 3 * 50000 + n % 3 * 1000;
    }

    private static readonly Dictionary<int, VoiceBankChoice> ByBank = BuildIndex();

    private static Dictionary<int, VoiceBankChoice> BuildIndex()
    {
        var index = new Dictionary<int, VoiceBankChoice>();
        for (int race = 0; race < RaceNames.Length; race++)
        for (int sex = 0; sex < 2; sex++)
        for (int n = 1; n <= 12; n++)
        {
            var choice = new VoiceBankChoice(race, sex, n, CalculateBank(race, sex, n), sex == 1 && (race is 5 or 7));
            index.Add(choice.BaseId, choice);
        }
        return index;
    }

    internal static VoiceBankChoice? FindByBank(int baseId) => ByBank.GetValueOrDefault(baseId);

    internal static VoiceBankChoice? FindByNative(int race, int tribe, int sex, int voiceId)
    {
        int raceIndex = race == 1 ? tribe switch { 1 => 0, 2 => 1, _ => -1 } : race is >= 2 and <= 8 ? race : -1;
        if (raceIndex < 0 || sex is < 0 or > 1 || voiceId <= 0) return null;
        int index = Array.IndexOf(NativeIds[raceIndex * 2 + sex], voiceId);
        return Get(raceIndex, sex, index + 1);
    }
}
