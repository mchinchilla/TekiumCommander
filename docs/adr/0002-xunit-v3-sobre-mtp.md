# 0002 — xUnit v3 sobre Microsoft.Testing.Platform

**Estado:** aceptada · 2026-12-01

## Contexto
`dotnet test` en .NET 11 soporta Microsoft.Testing.Platform (MTP) de forma nativa. Los proyectos de test bajo MTP son
ejecutables propios, sin `Microsoft.NET.Test.Sdk` ni VSTest.

## Decisión
- Framework: **xUnit v3** (`xunit.v3.mtp-v2`), proyectos de test con `OutputType=Exe`.
- Runner: MTP, activado en `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`).
- `tests/Directory.Build.props` importa el raíz y solo suprime `CS1591` (los métodos de test son públicos por el runner,
  no son API).
- Los proyectos de test se crean cuando tienen su primer test: MTP falla con cero tests y un proyecto vacío no aporta.
  `Core.Tests` y `FileSystem.Tests` nacen en M1; `Benchmarks` también en M1, con el primer presupuesto.

## Consecuencias
Sin VSTest. `Tekium.Commander.Architecture.Tests` existe desde M0 y verifica el grafo de proyectos de `PLAN.md` §2
leyendo los `.csproj`: los metadatos del ensamblado omiten referencias no usadas, así que no sirven para esta regla
(comprobado: una referencia prohibida App → FileSystem pasaba inadvertida).
