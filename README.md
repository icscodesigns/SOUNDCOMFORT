# SoundComfort

Volumen cómodo y diálogos claros en todo lo que suena en tu PC con Windows: películas, series, YouTube, juegos…
SoundComfort sube los diálogos bajos, contiene las explosiones y mantiene el sonido cerca del **nivel de confort** que elijas.

Autor: **icscodesings**

## Instalar

1. Ejecuta `SoundComfort-Setup.exe`.
2. Pulsa **Instalar** y acepta el aviso de Windows (una sola vez).
3. Listo: se activa en tu salida de audio actual y se abre la ventana.

Para desinstalar: *Configuración > Aplicaciones > SoundComfort > Desinstalar*. Tus dispositivos vuelven a quedar exactamente como estaban.

## Usar

- **Dial de confort (1–10):** el volumen al que quieres oírlo todo. 6 es un nivel de salón.
- **Perfiles:** Cine equilibrado, Diálogos claros, Volumen bajo nocturno, Música o Personalizado.
- **Ajustes finos:** cada ajuste explica debajo qué cambia al subirlo o bajarlo.
- **Mantén para oír el original:** compara con el sonido sin procesar, al mismo volumen.
- **Ctrl+Alt+S:** activa o desactiva el procesado desde cualquier sitio.
- Al cerrar la ventana sigue funcionando desde la bandeja del sistema. Con "Salir" en la bandeja el efecto queda sin procesar (el audio pasa sin cambios) hasta que vuelvas a abrir la app.

Si no notas ningún efecto en tu dispositivo, abre **Dispositivos** y prueba **Modo alternativo**.

## Cómo funciona

| Parte | Carpeta | Qué hace |
|---|---|---|
| Motor de sonido | `engine/` | Medidor de sonoridad (ITU-R BS.1770), detector de voz, nivelador anclado al diálogo, compresor de 3 bandas, realce de diálogo y limitador de picos verdaderos con 5 ms de anticipación. |
| Efecto de audio | `apo/` | DLL que Windows carga en su motor de audio (APO) y aplica el motor a todo el sonido del dispositivo. |
| Memoria compartida | `shared/` | Canal entre la app y el efecto: ajustes en un sentido, medidores en el otro. |
| App | `app/` | Ventana, bandeja, atajo, registro del efecto en los dispositivos; también es el instalador. |
| Herramientas | `tools/` | `sc_offline`: procesa un WAV y genera una escena de película de prueba. |

## Compilar

En Windows con Visual Studio 2022 (C++) y .NET 8 SDK:

```bat
cmake -S . -B build-win -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build build-win
build-win\sc_tests.exe
build-win\apo\sc_apo_host_test.exe build-win\apo\SoundComfortApo.dll
dotnet test app\SoundComfort.Core.Tests
dotnet publish app\SoundComfort.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

`publish\SoundComfort.exe` es el instalador (renómbralo a `SoundComfort-Setup.exe`). `SoundComfort.exe --selftest <carpeta>` genera capturas de la interfaz con audio simulado.

GitHub Actions (`.github/workflows/build.yml`) hace todo esto automáticamente en cada cambio.

## Licencia

Copyright (c) icscodesings. Todos los derechos reservados.
