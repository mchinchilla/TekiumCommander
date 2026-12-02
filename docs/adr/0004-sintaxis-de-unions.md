# 0004 — Sintaxis real de las unions de C# 15

**Estado:** aceptada · 2026-12-01 · corrige el ejemplo de `PLAN.md` §2

## Contexto
`PLAN.md` §2 mostraba los casos declarados dentro del cuerpo de la union (`Ok(long BytesCopied);`). En el SDK 11.0.100 esa
forma **no compila** (`CS9370: A union declaration must specify at least one case type`). La forma que compila es una
lista de tipos de caso declarados aparte:

```csharp
public readonly record struct Ok(long BytesCopied);
public readonly record struct Denied(string Path);
public union CopyOutcome(Ok, Denied /*, ... */);
```

Verificado dentro de `Abstractions`, con `IsAotCompatible`, `AnalysisLevel=latest-all`, `TreatWarningsAsErrors` y
runtime-async: compila sin diagnósticos, y el `switch` sobre la union es exhaustivo sin rama `_`.

## Decisión
- Toda union va en `Abstractions` (o donde aplique por capa) con sus casos como `readonly record struct` en su propio
  archivo, salvo que el caso necesite identidad de referencia.
- Los casos se nombran con el prefijo del resultado cuando colisionarían entre unions (`CopyDenied`, `ListDenied`) o se
  comparten cuando significan lo mismo (`Denied(string Path)` puede ser caso de varias unions).
- Se usa union en todo resultado esperado de I/O (invariante 3) y también en el núcleo donde un valor es "uno de N"
  (p. ej. resolución de conflictos, estado de una transferencia), en lugar de jerarquías de clases o enums + campos
  opcionales.
- Nunca un `switch` con rama `_` sobre una union: anula la exhaustividad, que es la razón de usarlas.
