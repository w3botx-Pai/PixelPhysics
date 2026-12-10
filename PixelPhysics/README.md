# PixelPhysics (C# + Godot)

Port del laboratorio de física de píxeles a Godot 4.7 / C# (.NET 8), con el núcleo de
simulación separado del motor.

## Estructura

- `src/Sim/` — simulación pura en C#, sin referencias a Godot.
- `tests/Sim.Tests/` — xUnit sobre el núcleo.
- `game/` — proyecto Godot: render, entrada, HUD y audio.

## Ejecutar

Requisitos: Godot 4.4+ (.NET/Mono) y .NET 8 SDK. El proyecto incluido usa Godot 4.7.2.

```powershell
dotnet build PixelPhysics.slnx
```

Abre `game/project.godot` con Godot y pulsa F5, o:

```powershell
godot --path game
```

## Controles

| Acción | Escritorio | Táctil |
| --- | --- | --- |
| Mover | A/D o flechas | Botones `<` `>` |
| Saltar | Espacio/W/↑ | Botón `SALTO` |
| Pintar | Clic izquierdo | Arrastrar un dedo |
| Borrar | Clic derecho o E | Botón `E` + arrastrar |
| Explosión | X | Botón `BOOM` |
| Material | 1–7 | Paleta superior |
| Pincel | `[` `]`, botones `-` `+` | Botones `-` `+` |
| Reiniciar | R | Botón `R` |

Materiales: 1 piedra, 2 arena, 3 agua, 4 madera, 5 fuego, 6 vapor, 7 ceniza.

## Arquitectura

- **Tick fijo de 30 Hz.** `TickClock` convierte el tiempo de frame (double, frontera) en
  ticks enteros.
- **Q16.16 fuera del fluido.** Grid, jugador y partículas balísticas siguen usando `Fix`
  (`src/Sim/Fix.cs`).
- **SPH PBF Float32 autoritativo.** `src/Sim/Fluid/FluidSystem.cs` usa arrays SoA
  preasignados y `MathF`, con las fórmulas y parámetros de `sph.js`: hasta 3500 partículas,
  tres subpasos (dos por encima de 2200), tres iteraciones, `h=2.4`, espaciado `1.2`,
  gravedad 700, rapidez máxima 300, `EPS=0.10`, `XSPH=0.25` y desplazamiento máximo 0.45.
  Los arrays de trabajo no se asignan durante el tick; el desbordamiento de la lista de pares
  recorre vecinos completos sin truncarlos.
- **Límite de determinismo revisado.** A petición explícita del usuario, Float32 sustituye
  el contrato anterior de fluido Q16.16. El estado SPH y `StateHash` son repetibles con la
  misma semilla en el mismo host/arquitectura; `MathF` y el comportamiento del runtime no
  garantizan hashes bit a bit entre plataformas. Por tanto, el lockstep no debe mezclar
  arquitecturas como si el hash fuera universal: requiere la misma plataforma o recuperación
  por snapshot/estado autoritativo.
- **RNG determinista.** `SimRng` (PCG32) genera toda la aleatoriedad autoritativa;
  `Chance(n, d)` sustituye los antiguos umbrales probabilísticos. La semilla de conveniencia
  de `Simulation` es `0xC0FFEE`; las sesiones de juego pueden proporcionar otra.
- **Mundo por chunks** de 32×32 con versiones y despertar por actividad; el render solo
  repinta chunks modificados.
- **Acoplamiento del fluido con gameplay:** presión, viscosidad, colisiones barridas contra
  el grid, onda de explosión y `WaterMask` son autoritativos; el agua no vive en el grid.
- **Jugador autoritativo** dentro de `Simulation`, con AABB 4×12, colisiones barridas,
  auto-step, coyote time y buffer de salto. `StateHash` incluye grid, fluido, máscara,
  partículas balísticas y de agua (posición y velocidad), chunks, RNG, jugador y comandos
  pendientes. El límite de partículas SPH se informa como error en vez de descartar agua.
- **Audio sintetizado** en runtime (`AudioFx`), sin assets: "toc" al pintar y "boom" con
  ruido filtrado + barrido de seno.

## Pruebas

```powershell
dotnet test tests/Sim.Tests/PixelPhysics.Sim.Tests.csproj
```

Cubren Q16.16, mundo/chunks, materiales y reacciones, explosión, jugador, SPH (conservación,
finitud con explosiones, estabilidad de máscara, repetibilidad same-host, tanque cerrado,
presión, cohesión y evaporación) y RNG.

## Medición de rendimiento

`FluidBenchmarkTests` mide el solver real con 3500 partículas: tres ejecuciones, 120 ticks
de calentamiento/JIT por ejecución y 100 ticks medidos (300 muestras). Informa media, p95,
p99 y bytes asignados por tick; en Release comprueba media inferior a 20 ms. Exporta el estado
Float32 inicial para la comparación headless con Node; el test no mide Godot ni el renderer.

```powershell
$env:PIXELPHYSICS_BENCHMARK_STATE_DIR = Join-Path $env:TEMP "PixelPhysics\SphFloat32"
dotnet test tests/Sim.Tests/PixelPhysics.Sim.Tests.csproj -c Release --no-restore `
  --filter FullyQualifiedName~FluidBenchmarkTests --logger "console;verbosity=detailed"
node --expose-gc tests/Sim.Tests/SphReferenceBenchmark.js `
  (Join-Path $env:PIXELPHYSICS_BENCHMARK_STATE_DIR "fluid-3500-float32.json")
```

El runner Node es una referencia headless de `sph.js`, no una medición de Phaser ni de
navegador. Ambos reciben el mismo estado Float32, pero el motor JavaScript usa operaciones
Number y el port C# `MathF`; no se promete igualdad numérica. Ninguno mide el renderer/GPU de
Godot ni equivale a FPS del juego; ese rendimiento necesita una medición del motor en ejecución.

## Notas

- El agua se pinta con la herramienta 3 y se simula como SPH; la piscina de demostración
  está en un tanque sobre la plataforma derecha.
- El pintado táctil sigue un dedo concreto y no pinta debajo de los botones del HUD.
- Exportar a Android/iOS requiere instalar las plantillas y SDK correspondientes; el
  proyecto ya declara la feature `Mobile` y landscape por defecto.
