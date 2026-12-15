// Pley Local : les modèles proposés, chacun épinglé à un commit Hugging Face avec sa taille, son SHA-256 et les mesures
// du banc Pley Local (docs/etudes/pley-local.md, section 4). Les notes sont celles du banc (runner GitHub windows-2025,
// 4 threads, sans carte graphique), jamais des chiffres d’éditeur ; Qwen4 (expérimental, 11 décembre 2026) dit ce qui
// a été mesuré et ce qui reste à mesurer.
// Écartés après mesure : Qwen3.5 0.8B (2 questions en français sur 12), Gemma 4 E4B (1 élément d’écran sur 9, plus lent
// que Qwen3.5 4B sans rien de mieux) et LFM3 1.7B (licence restreinte, 4 actions rapides sur 10).
// Les débits viennent de processeurs de serveur différents d’un modèle à l’autre (Source) : ils donnent un ordre de
// grandeur, pas un classement fin.

using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.LocalLlm;

internal static class LocalLlmPins
{
    private const string Qwen4Repository = "unsloth/Qwen4-35B-A3B-GGUF";
    private const string Qwen4Revision = "3260a77d6f04ad2a5b227b1915b6a1d148140fad";

    /// <summary>
    /// Le même dépôt unsloth sur ModelScope, source officielle de secours quand Hugging Face est refusé : les 5 fichiers y ont
    /// la même taille et le même SHA-256 (vérifié le 11 décembre 2026 en CI, Linux et Windows, commit épinglé).
    /// </summary>
    private static readonly GgufMirror Qwen4ModelScope = new("unsloth/Qwen4-35B-A3B-GGUF", "926874980b8daeb472a04dbf521236a97e0f2327");

    /// <summary>
    /// Qwen4 35B-A3B : la table engram (2e partie, 11,5 Go, identique pour toutes les quantifications) reste sur le
    /// processeur et n’est lue qu’à la demande ; pas de réflexion avant de répondre ; cache du prompt réutilisé. Options
    /// vérifiées sur llama.cpp b13146 par le banc du 10 décembre 2026.
    /// </summary>
    private static readonly IReadOnlyList<string> Qwen4Arguments =
        ["-fa", "on", "-ot", "per_layer_token_embd=CPU", "--load-mode", "mmap", "--lazy-mode", "on", "--reasoning", "off", "--cache-reuse", "256"];

    private static readonly GgufFile Qwen4Projector =
        new(Qwen4Repository, Qwen4Revision, "mmproj-F16.gguf", "3805de49141d2695d7d399ec67766b9f9d9b5f7b00050c1f3e78b3793be77ac6", 899_283_200, "F16", Mirror: Qwen4ModelScope);

    public static IReadOnlyList<LocalLlmModel> Models { get; } =
    [
        // Pley Local expérimental (11 décembre 2026) : Qwen4 35B-A3B, profil Pro pour les cartes NVIDIA.
        new("qwen4-35b-a3b-q4km", "Qwen4 35B-A3B", "Alibaba Qwen", 35,
            new GgufFile(Qwen4Repository, Qwen4Revision, "Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf", "d37d19099ff3c2eebc58c0bea9e0919fb4a1a4697d61e6081660762489b5f433", 23_664_328_800, "UD-Q4_K_M", "UD-Q4_K_M", Qwen4ModelScope),
            Qwen4Projector,
            "Apache 2.0", false, true, LocalLlmTier.Pro, null,
            "Le plus juste : experts en mémoire vive, cache sur la carte NVIDIA. Il faut 32 Go de mémoire vive et un SSD.")
        {
            ExtraParts = [new GgufFile(Qwen4Repository, Qwen4Revision, "Qwen4-35B-A3B-UD-Q4_K_M-00002-of-00002.gguf", "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4", 11_520_258_240, "IQ4_NL", "UD-Q4_K_M", Qwen4ModelScope)],
            ServerArguments = Qwen4Arguments,
            MixtureOfExperts = true,
            Experimental = true,
            DefaultContextTokens = 32768,
            EstimatedRunningBytes = 27L * 1024 * 1024 * 1024,
            RecommendedVramBytes = 8L * 1024 * 1024 * 1024,
            Notes =
            [
                "Non mesuré par notre banc : trop lourd pour les machines de test sans carte graphique. C’est ce que cette bêta doit mesurer.",
                "Publié : 25 à 34 jetons/s sur une RTX 3060 12 Go, experts en mémoire vive. Mémoire : environ 24 Go répartis entre la carte et la mémoire vive, plus la table engram lue à la demande sur le disque.",
            ],
        },
        new("qwen4-35b-a3b-iq2xxs", "Qwen4 35B-A3B compact", "Alibaba Qwen", 35,
            new GgufFile(Qwen4Repository, Qwen4Revision, "Qwen4-35B-A3B-UD-IQ2_XXS-00001-of-00002.gguf", "a3279790ac5ed52479275f9d7877f473f98261620541184d51a46d4414e2cc3b", 11_876_524_128, "UD-IQ2_XXS", "UD-IQ2_XXS", Qwen4ModelScope),
            Qwen4Projector,
            "Apache 2.0", false, true, LocalLlmTier.Pro, null,
            "Tient entièrement dans une carte NVIDIA de 16 Go : le plus rapide, un peu moins précis que la version complète.")
        {
            ExtraParts = [new GgufFile(Qwen4Repository, Qwen4Revision, "Qwen4-35B-A3B-UD-IQ2_XXS-00002-of-00002.gguf", "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4", 11_520_258_240, "IQ4_NL", "UD-IQ2_XXS", Qwen4ModelScope)],
            ServerArguments = Qwen4Arguments,
            MixtureOfExperts = true,
            Experimental = true,
            DefaultContextTokens = 32768,
            EstimatedRunningBytes = 14L * 1024 * 1024 * 1024,
            RecommendedVramBytes = 14L * 1024 * 1024 * 1024,
            Notes =
            [
                "Banc du 10 déc. 2026 : 51 réussites sur 56, le meilleur score mesuré (outils 14/14, français 11/12, éléments montrés 7/9, lecture d’écran 3/3).",
                "Sans carte graphique (4 cœurs) : 7,7 jetons/s et 13 Go de mémoire. Sur une carte NVIDIA de 16 Go : vitesse à mesurer sur votre PC.",
            ],
        },

        new("gemma-4-e2b", "Gemma 4 E2B", "Google", 5.1,
            new GgufFile("ggml-org/gemma-4-E2B-it-GGUF", "2a8538c2e2d4687953a86c422c7c623cfd022880", "gemma-4-E2B-it-Q4_0.gguf", "8e30dff3ac4c8434c49a7036fa15564bdbb6044e42bf04550bf1a096ad7e6a52", 2_841_481_184, "Q4_0"),
            new GgufFile("ggml-org/gemma-4-E2B-it-GGUF", "2a8538c2e2d4687953a86c422c7c623cfd022880", "mmproj-gemma-4-E2B-it-Q8_0.gguf", "042cc2561806cd3b5cb5efb25cab76911e3100c43cc09d854904f921924b1429", 557_368_096, "Q8_0"),
            "Apache 2.0", false, true, LocalLlmTier.Light,
            new LocalLlmMeasures(French: 8, Tools: 8, Pointing: 4, Reading: 3,
                GenerationTokensPerSecond: 13.4, FirstAnswerSeconds: 1.4, ScreenAnswerSeconds: 13.5,
                PeakMemoryBytes: 3_898_736_640, Source: "banc du 4 déc. 2026, INTEL XEON PLATINUM 8573C"),
            "Le plus léger qui parle bien français : pour les PC de 8 Go, réponses rapides, montre moins bien les éléments de l’écran."),
        new("qwen3.5-4b", "Qwen3.5 4B", "Alibaba Qwen", 4,
            new GgufFile("ggml-org/Qwen3.5-4B-GGUF", "8d43d974efc48399cb58957ad49c8b26bf5a109c", "Qwen3.5-4B-Q4_K_M.gguf", "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14", 3_032_091_584, "Q4_K_M"),
            new GgufFile("ggml-org/Qwen3.5-4B-GGUF", "8d43d974efc48399cb58957ad49c8b26bf5a109c", "mmproj-Qwen3.5-4B-Q8_0.gguf", "5a5ba634d46f9888599963bfc52194eadf099e1efdbee46d71957d911cf62654", 366_894_560, "Q8_0"),
            "Apache 2.0", false, true, LocalLlmTier.Balanced,
            new LocalLlmMeasures(French: 9, Tools: 10, Pointing: 8, Reading: 3,
                GenerationTokensPerSecond: 13.5, FirstAnswerSeconds: 3.4, ScreenAnswerSeconds: 20.5,
                PeakMemoryBytes: 6_771_060_736, Source: "banc du 4 déc. 2026, AMD EPYC 9V45 96-Core"),
            "Le meilleur compromis mesuré pour un PC de bureau : actions rapides fiables, montre les éléments de l’écran, lit les captures."),
        new("qwen3.5-9b", "Qwen3.5 9B", "Alibaba Qwen", 9,
            new GgufFile("unsloth/Qwen3.5-9B-GGUF", "3885219b6810b007914f3a7950a8d1b469d598a5", "Qwen3.5-9B-Q4_K_M.gguf", "03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8", 5_680_522_464, "Q4_K_M"),
            new GgufFile("unsloth/Qwen3.5-9B-GGUF", "3885219b6810b007914f3a7950a8d1b469d598a5", "mmproj-F16.gguf", "f70dc3509053962b0d0d3ee8a7eacebf5d60aa560cad78254ae8698516ae029f", 918_166_080, "F16"),
            "Apache 2.0", false, true, LocalLlmTier.Strong,
            new LocalLlmMeasures(French: 10, Tools: 10, Pointing: 6, Reading: 3,
                GenerationTokensPerSecond: 6.2, FirstAnswerSeconds: 3.1, ScreenAnswerSeconds: 63.7,
                PeakMemoryBytes: 9_591_144_448, Source: "banc du 4 déc. 2026, AMD EPYC 7763 64-Core"),
            "Le meilleur français mesuré, mais deux fois plus lent : pour une carte graphique ou un PC de 24 Go et plus."),
        new("qwen3.5-2b", "Qwen3.5 2B", "Alibaba Qwen", 2,
            new GgufFile("unsloth/Qwen3.5-2B-GGUF", "f6d5376be1edb4d416d56da11e5397a961aca8ae", "Qwen3.5-2B-Q4_K_M.gguf", "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223", 1_280_835_840, "Q4_K_M"),
            new GgufFile("unsloth/Qwen3.5-2B-GGUF", "f6d5376be1edb4d416d56da11e5397a961aca8ae", "mmproj-F16.gguf", "7035e9cb8d7c6a9681d07eef9a364783e86ea4cd73faab2eabb4f43a101830c7", 668_227_264, "F16"),
            "Apache 2.0", false, true, LocalLlmTier.Optional,
            new LocalLlmMeasures(French: 4, Tools: 5, Pointing: 5, Reading: 3,
                GenerationTokensPerSecond: 29.5, FirstAnswerSeconds: 1.3, ScreenAnswerSeconds: 10.8,
                PeakMemoryBytes: 4_095_160_320, Source: "banc du 4 déc. 2026, AMD EPYC 9V45 96-Core"),
            "Très rapide, mais se trompe souvent en français et sur les actions rapides."),
        new("ministral-3-3b", "Ministral 3 3B", "Mistral AI", 3,
            new GgufFile("mistralai/Ministral-3-3B-Instruct-2512-GGUF", "eb599d408350ea2bb60452cb86be7c7b2fc28227", "Ministral-3-3B-Instruct-2512-Q4_K_M.gguf", "9ed150d4367e68df0ac8e1540f6ddc65b42d0ee26378329d1ecbca60f93fc5f8", 2_147_023_008, "Q4_K_M"),
            new GgufFile("mistralai/Ministral-3-3B-Instruct-2512-GGUF", "eb599d408350ea2bb60452cb86be7c7b2fc28227", "Ministral-3-3B-Instruct-2512-BF16-mmproj.gguf", "70ca26e41ecea9da997e2887462ad68b848fbf64da011ff4107bbe7353519ee0", 841_501_856, "F16"),
            "Apache 2.0", false, true, LocalLlmTier.Optional,
            new LocalLlmMeasures(French: 8, Tools: 10, Pointing: 6, Reading: 3,
                GenerationTokensPerSecond: 14.8, FirstAnswerSeconds: 4.1, ScreenAnswerSeconds: 27.7,
                PeakMemoryBytes: 6_773_334_016, Source: "banc du 4 déc. 2026, AMD EPYC 7763 64-Core"),
            "Actions rapides fiables, mais lent à démarrer et à lire une capture sur le processeur."),
        new("ministral-3-8b", "Ministral 3 8B", "Mistral AI", 8,
            new GgufFile("mistralai/Ministral-3-8B-Instruct-2512-GGUF", "0102285ad796bd99af90f58de616092e5630e970", "Ministral-3-8B-Instruct-2512-Q4_K_M.gguf", "33e7a72cf5e6e2cfc2f2847075acc013d68bba023e35310cef86b5cf8fdca761", 5_198_911_904, "Q4_K_M"),
            new GgufFile("mistralai/Ministral-3-8B-Instruct-2512-GGUF", "0102285ad796bd99af90f58de616092e5630e970", "Ministral-3-8B-Instruct-2512-BF16-mmproj.gguf", "e799380f596d152ff4026a72d409ecc89c96cd437676804bc3f2ab3bd6b486ec", 858_283_168, "F16"),
            "Apache 2.0", false, true, LocalLlmTier.Optional,
            new LocalLlmMeasures(French: 9, Tools: 10, Pointing: 7, Reading: 3,
                GenerationTokensPerSecond: 6.3, FirstAnswerSeconds: 4.3, ScreenAnswerSeconds: 34.6,
                PeakMemoryBytes: 11_822_137_344, Source: "banc du 4 déc. 2026, AMD EPYC 9V74 80-Core"),
            "Juste et bon pour montrer l’écran, mais lourd (11 Go) et lent sans carte graphique."),
        new("granite-4.2-3b", "Granite 4.2 3B", "IBM", 3,
            new GgufFile("ibm-granite/granite-4.2-3b-GGUF", "c40945d71cd90f249a56985e8155551a9188dc30", "granite-4.2-3b-Q4_K_M.gguf", "e0406663965846ae22a403456eb826ccce5f450840491f71952f18a7cb78e7d5", 2_244_011_552, "Q4_K_M"),
            null,
            "Apache 2.0", false, true, LocalLlmTier.Optional,
            new LocalLlmMeasures(French: 8, Tools: 6, Pointing: 9, Reading: null,
                GenerationTokensPerSecond: 14.1, FirstAnswerSeconds: 2.7, ScreenAnswerSeconds: 13.1,
                PeakMemoryBytes: 5_103_910_912, Source: "banc du 4 déc. 2026, AMD EPYC 7763 64-Core"),
            "Ne voit pas les images : il montre les éléments d’après le texte de l’écran, et se trompe plus souvent sur les actions rapides."),
    ];
}
