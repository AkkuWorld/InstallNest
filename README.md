<p align="center">
  <img src="assets/logo.png" width="120" alt="InstallNest">
</p>

<h1 align="center">InstallNest</h1>

<p align="center">
  <strong>Tus aplicaciones nuevas, en su nido.</strong><br>
  Descubre e instala aplicaciones con winget desde una ventana bonita. Gratis, sin cuentas y sin publicidad.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Estado-Beta-orange?style=for-the-badge" alt="Beta">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?style=for-the-badge" alt="Windows 10 y 11">
  <img src="https://img.shields.io/badge/Precio-Gratis-2ea44f?style=for-the-badge" alt="Gratis">
  <a href="https://paypal.me/akkuworld"><img src="https://img.shields.io/badge/Donar-PayPal-00457C?style=for-the-badge" alt="Donar con PayPal"></a>
</p>

> ⚠️ **InstallNest 0.1.0 está en beta temprana.** Funciona, pero seguimos puliéndola. Si algo falla, cuéntanoslo en Issues.

## ¿Qué es InstallNest?

Estrenar computadora (o formatearla) suele significar buscar instalador por instalador. InstallNest pone cara amable al catálogo de **winget**, el gestor de paquetes oficial de Microsoft, y hace el trabajo dentro de la propia aplicación:

- **Explora todo el catálogo** (17.000+ aplicaciones) en una lista con scroll infinito, filtra escribiendo y marca las que quieras.
- **Instala de verdad, en la ventana**: progreso por aplicación, estados, reintentos y resumen. Nada de copiar comandos ni consolas.
- **Sabe lo que ya tienes**: marca «ya instalada», avisa de actualizaciones y permite actualizar o desinstalar.
- **Packs sin cuenta**: guarda tu selección en un solo archivo `.appnest` y llévala a otro equipo o compártela. Compatible con [AppNest](https://github.com/AkkuWorld/AppNest): un pack de InstallNest se restaura en AppNest y una copia de AppNest se abre aquí.
- **Sin servidor propio**: habla directamente con el winget de tu PC, con caché local para ir rápido y seguir funcionando sin conexión.
- **Gratis**, sin cuentas, sin suscripción y sin publicidad. Las donaciones son voluntarias y no bloquean ninguna función.

InstallNest es la tercera aplicación de la familia AkkuWorld: [AppNest](https://github.com/AkkuWorld/AppNest) guarda lo que tienes, [DriverNest](https://github.com/AkkuWorld/DriverNest) cuida tus drivers e InstallNest te ayuda a elegir e instalar lo nuevo.

## Características

- 🔍 **Descubrir:** todo el catálogo de winget en una lista virtualizada con scroll infinito y filtro en vivo por nombre, ID o editor; nombre, editor, **ID exacto** y versión de cada paquete. El índice oficial de Microsoft se descarga la primera vez (~24 MB) y queda en caché local 24 h.
- ⭐ **Esenciales:** selección curada para equipo nuevo (navegadores, multimedia, utilidades, trabajo, comunicación, creatividad y juegos).
- ✅ **Ya instalada / actualización disponible:** cruce automático con lo instalado en tu equipo.
- 🧹 **Quitar selección:** un botón junto al contador desmarca de una vez todo lo marcado en Descubrir, Esenciales y Packs.
- 📦 **Instalación por lotes** con progreso, registro en vivo, reintento sin modo silencioso y botón para detener.
- 🧪 **Simular sin instalar:** recorre todo el proceso sin tocar nada.
- 🗂️ **Packs `.appnest`** guardables y compartibles sin registrarte en ningún sitio.
- 🗑️ **Mis aplicaciones:** actualiza todo de un tirón o desinstala lo que ya no uses, con confirmación.
- 🌐 **Español / English** con selector de idioma dentro de la app; cambia al instante sin perder tu selección.
- ⟳ **Auto-actualización:** el símbolo junto a la versión, abajo a la izquierda, busca en GitHub y, si hay una versión más nueva, la descarga e instala sola.
- 🧪 **Modo simulación** (`InstallNest.exe --simulate`) con datos de ejemplo para probar la interfaz sin tocar nada real.

## Descarga

Descarga `InstallNest.exe` desde la sección **Releases** de este repositorio y ejecútalo. No necesita instalación. Necesita Windows 10/11 con winget (Instalador de aplicaciones de Microsoft Store, incluido de serie).

## Paso a paso

1. Ejecuta `InstallNest.exe` y acepta el aviso de administrador (UAC).
2. En **«1 · Descubrir»** baja por todo el catálogo o escribe para filtrar, o en **«2 · Esenciales»** marca las básicas para un equipo nuevo.
3. Revisa el **ID y el editor exactos** de cada una. Si ya la tienes, saldrá marcada como «Ya instalada ✓».
4. Pulsa **«Instalar seleccionadas»** (abajo a la izquierda). Si te arrepientes de lo marcado, **«Quitar selección»** lo desmarca todo de un clic. Se instalan una a una, con su progreso y registro. Si quieres probar antes, **«Simular sin instalar»**.
5. En **«3 · Mis aplicaciones»** actualiza lo que tenga versión nueva o desinstala lo que sobre.
6. En **«4 · Packs»** guarda tu selección en un archivo `.appnest` para el próximo equipo, o abre un pack que te hayan pasado.

## Avisos importantes

- ⚠️ **El catálogo de winget lo mantiene la comunidad**, no siempre el editor de cada programa. Revisa siempre el **ID exacto** y el editor antes de instalar; puede haber paquetes con nombres parecidos.
- InstallNest **no aloja instaladores**: quien descarga e instala es winget, desde la fuente indicada en cada paquete.
- Algunas aplicaciones de pago o con licencia necesitan tu cuenta o clave; InstallNest instala el programa, no la licencia.
- Si un instalador pide interacción, InstallNest reintenta sin modo silencioso y verás sus ventanas.
- Desinstalar puede borrar o conservar los datos de la aplicación según el programa. ⚠️ **Desinstala bajo tu propio riesgo.**
- Como es beta y no está firmada, Windows SmartScreen puede avisar al abrirla: «Más información» → «Ejecutar de todas formas».

## Preguntas frecuentes

**¿Necesito una cuenta?**
No. Ni para buscar, ni para instalar, ni para guardar packs. Tu selección vive en tu equipo.

**¿En qué se diferencia de AppNest?**
AppNest responde «¿qué tenía en mi equipo viejo?» escaneando tu PC. InstallNest responde «¿qué quiero en este equipo?» explorando el catálogo. Comparten el formato `.appnest`, así que se entienden entre sí.

**¿Funciona sin internet?**
La búsqueda usa caché local y los packs se abren sin conexión, pero instalar necesita internet para que winget descargue.

**¿Por qué pide administrador?**
winget instala para todo el equipo y algunos instaladores lo exigen; pedirlo al abrir evita fallos a mitad de lote.

## Compilar desde el código

Con el compilador de C# de .NET Framework 4.8:

```
csc @build.rsp
```

El ejecutable queda en `dist\InstallNest.exe`.

## Estructura

```
src/      Código fuente (C# / WPF, sin XAML)
assets/   Icono y logos
```

---

<p align="center">
  🪺 <strong>AkkuWorld</strong> — pequeño grupo creando aplicaciones gratuitas y útiles.<br>
  Toda donación es bienvenida: <a href="https://paypal.me/akkuworld">paypal.me/akkuworld</a>
</p>
