// Pley Local : la version de llama.cpp que l’application installe. Tailles et SHA-256 relevés le 11 décembre 2026 sur la
// release ggml-org/llama.cpp b13146 (empreintes publiées par GitHub, relevées par le workflow pley-local-kit-pins.yml,
// run 48744436691). Changer de version : relancer le banc Pley Local, puis mettre à jour le tag, les tailles et les
// empreintes ensemble.

namespace OpenClicky.Core.LocalLlm;

internal static class LlamaCppPins
{
    public const string Tag = "b13146";

    public static IReadOnlyList<LlamaCppPackage> Packages { get; } =
    [
        new("cpu-x64", LlamaBackend.Cpu, CpuArchitecture.X64, "Processeur (x64)",
            [new("llama-b13146-bin-win-cpu-x64.zip", 25_679_655, "8664888616ebdfbccf2c0bc0f41506631c36eaff766e220deaf40a5d8a28cdc8")]),
        new("cpu-arm64", LlamaBackend.Cpu, CpuArchitecture.Arm64, "Processeur (ARM64)",
            [new("llama-b13146-bin-win-cpu-arm64.zip", 13_677_341, "e774605595371db996cc4bdb6980af4329ca16556e7949417b54e432486277cb")]),
        new("vulkan-x64", LlamaBackend.Vulkan, CpuArchitecture.X64, "Carte graphique (Vulkan)",
            [new("llama-b13146-bin-win-vulkan-x64.zip", 38_788_427, "58b409381586c749e74fca92e13223056a1723180e15600c27fc421a69b32257")]),
        // CUDA : le plus rapide sur NVIDIA, et le seul qui garde les experts de Qwen4 en mémoire vive avec un cache sur la
        // carte. 769 Mo à télécharger avec les bibliothèques CUDA. CUDA 12.4 pour toutes les cartes RTX récentes.
        new("cuda-12.4-x64", LlamaBackend.Cuda, CpuArchitecture.X64, "Carte NVIDIA (CUDA 12.4)",
        [
            new("llama-b13146-bin-win-cuda-12.4-x64.zip", 377_601_578, "e37933603b409a1e0d92e13ae335a8e06986300c72e930d7571174141dff4ca0"),
            new("cudart-llama-bin-win-cuda-12.4-x64.zip", 391_443_627, "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6"),
        ]),
        // CUDA 13.5 : pour les RTX 50 (Blackwell), avec un pilote 580 ou plus récent ; ne prend plus en charge les cartes
        // d’avant les RTX 20.
        new("cuda-13.5-x64", LlamaBackend.Cuda, CpuArchitecture.X64, "Carte NVIDIA (CUDA 13.5)",
        [
            new("llama-b13146-bin-win-cuda-13.5-x64.zip", 235_825_454, "131525629ffb25a675002e8a106d2e7f5225c74eae80a2e696d8fde6991e8b3b"),
            new("cudart-llama-bin-win-cuda-13.5-x64.zip", 426_314_199, "c2bf4cc202bfbaaa7a0b75f5082457c3811326947bb216059b72839d844e9cba"),
        ]),
    ];
}
