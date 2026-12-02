# 0001 — Solución `.slnx` y SDK fijado en `global.json`

**Estado:** aceptada · 2026-12-01

## Contexto
`PLAN.md` §3 nombraba `TekiumCommander.sln`. El SDK 11 crea `.slnx` por defecto (XML, legible, sin GUIDs) y Rider/VS/`dotnet` lo
soportan. En la máquina conviven SDK 10.x y 11.0.100.

## Decisión
- La solución es `TekiumCommander.slnx`, mantenida a mano (es XML corto; `dotnet sln add` se confunde con referencias transitivas).
- `global.json` fija el SDK `11.0.100` con `rollForward: latestFeature`. CI usa ese mismo archivo.

## Consecuencias
Un SDK 10 no puede compilar el repo por accidente. Cambiar de banda de SDK es un cambio explícito en `global.json`.
