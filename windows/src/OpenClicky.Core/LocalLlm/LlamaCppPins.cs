// Pley Local : la version de llama.cpp que l’application installe. Tailles et SHA-256 relevés le 4 décembre 2026 sur les
// archives téléchargées depuis la release ggml-org/llama.cpp b12939 (commit 0df4073). Changer de version : relancer le
// banc Pley Local, puis mettre à jour le tag, les tailles et les empreintes ensemble.

namespace OpenClicky.Core.LocalLlm;

internal static class LlamaCppPins
{
    public const string Tag = "b12939";

    public static IReadOnlyList<LlamaCppPackage> Packages { get; } =
    [
        new("cpu-x64", LlamaBackend.Cpu, CpuArchitecture.X64, "Processeur (x64)",
            [new("llama-b12939-bin-win-cpu-x64.zip", 25_586_205, "68a6b1fa1c3ed2ee6e0944fb2b377b6f751c6f6942d45d12ba186773332978be")]),
        new("cpu-arm64", LlamaBackend.Cpu, CpuArchitecture.Arm64, "Processeur (ARM64)",
            [new("llama-b12939-bin-win-cpu-arm64.zip", 13_530_056, "25a20d1065526ac4ff48c6cda335e13629b617f2339ef0587ccb850534b8b147")]),
        new("vulkan-x64", LlamaBackend.Vulkan, CpuArchitecture.X64, "Carte graphique (Vulkan)",
            [new("llama-b12939-bin-win-vulkan-x64.zip", 38_115_951, "c12b1deb323c3ec7158d6c16184fcd701b7da2ec5ad1c7d929c50931d3c14edf")]),
        // CUDA : plus rapide sur NVIDIA mais 767 Mo à télécharger (bibliothèques CUDA comprises), proposé seulement à la main.
        new("cuda-12.4-x64", LlamaBackend.Cuda, CpuArchitecture.X64, "Carte NVIDIA (CUDA 12.4)",
        [
            new("llama-b12939-bin-win-cuda-12.4-x64.zip", 375_371_797, "811c10c86ebef91d22bc03cf74c031f6f34f7fdfd1861002525cce0d5e05417b"),
            new("cudart-llama-bin-win-cuda-12.4-x64.zip", 391_443_627, "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6"),
        ]),
    ];
}
