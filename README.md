# IpDash

[![build](https://github.com/piogaretto/ipdash/actions/workflows/build.yml/badge.svg)](https://github.com/piogaretto/ipdash/actions/workflows/build.yml) [![codeql](https://github.com/piogaretto/ipdash/actions/workflows/codeql.yml/badge.svg)](https://github.com/piogaretto/ipdash/actions/workflows/codeql.yml) [![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/piogaretto/ipdash/badge)](https://scorecard.dev/viewer/?uri=github.com/piogaretto/ipdash) [![license](https://img.shields.io/badge/licencia-MIT-blue)](LICENSE)

App de escritorio para Windows que junta dos cosas que suelen requerir varias ventanas o comandos:

- **Servidor DHCP** configurable: rango de IPs, máscara, gateway, DNS, dominio, duración del lease y reservas por MAC. Muestra los leases en vivo y un registro de cada DISCOVER / OFFER / REQUEST / ACK.
- **Cambio rápido de IP** en cualquier adaptador: IP fija, máscara, gateway y DNS, o volver a DHCP con un clic. Perfiles que se aplican con un clic ("Casa", "Laboratorio"…), botón Deshacer, autocompletado de máscara y gateway, DNS predefinidos y aviso si la IP ya está en uso.
- **Bandeja del sistema**: clic derecho en el ícono para aplicar un perfil, volver a DHCP o iniciar/detener el servidor sin abrir la ventana.
- **Diagnóstico**: ping, traceroute, consulta DNS (A, AAAA, MX, TXT, NS, PTR, SOA contra cualquier servidor) y test de puertos TCP.
- **Español e inglés**: sigue el idioma de Windows, o se elige en el menú lateral.
- **Escáner de red**: encuentra equipos por ping y ARP (incluso los que no responden ping), con nombre, MAC, fabricante, latencia y puertos comunes abiertos. Abrir en navegador, escritorio remoto, reservar en DHCP y exportar a CSV.

Interfaz Fluent (estilo Windows 11) con [WPF-UI](https://github.com/lepoco/wpfui), tema claro/oscuro automático.

## Descargar

Próximamente en Microsoft Store (sin aviso de SmartScreen). Ver [docs/microsoft-store.md](docs/microsoft-store.md).

Cada push a `main` compila `IpDash.exe` en GitHub Actions (pestaña **Actions** → último run → artifact `IpDash-win-x64`).
Las versiones se publican en [Releases](https://github.com/piogaretto/ipdash/releases) con el `.exe`, el `.msix`, SBOM y checksums. El `.exe` es un único ejecutable, no necesita instalar .NET, pero como no está firmado Windows muestra el aviso de SmartScreen ("Más información" → "Ejecutar de todas formas").

La app pide permisos de administrador al abrir: los necesita para cambiar la configuración de red y para escuchar en el puerto UDP 67.

## Uso típico: darle IP a un equipo conectado por cable

1. **Servidor DHCP** → elegí el adaptador Ethernet.
2. Si no tiene IP fija, poné `192.168.50.1` como IP del servidor y tocá **Poner esta IP fija en el adaptador**.
3. **Sugerir** completa el rango, gateway y DNS. Ajustalos si querés.
4. **Iniciar servidor**. La primera vez se crea una regla del Firewall de Windows para UDP 67.
5. En la pestaña **Leases** de **Servidor DHCP** vas a ver el equipo cuando pida IP. Desde ahí podés reservarle esa IP.

## Compilar

Requiere el SDK de .NET 8.

```powershell
dotnet test
dotnet run --project src/IpDash.App
# ejecutable único:
dotnet publish src/IpDash.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## Estructura

| Carpeta | Contenido |
|---|---|
| `src/IpDash.Core` | Lógica sin interfaz: protocolo DHCP (RFC 2131/2132), motor de asignación, leases, configuración de adaptadores vía `netsh`. |
| `src/IpDash.App` | App WPF (MVVM con CommunityToolkit.Mvvm + WPF-UI). |
| `tests/IpDash.Core.Tests` | Tests xUnit del protocolo y del motor DHCP. |

La configuración y los leases se guardan en `%ProgramData%\IpDash\`.

## Limitaciones actuales

- Un solo rango (scope) a la vez, solo IPv4.
- Las respuestas a clientes nuevos van por broadcast (funciona con todos los clientes DHCP).
- No reemplaza a un servidor DHCP de producción; está pensado para laboratorio, configuración de equipos y redes chicas.

## Seguridad y privacidad

- Sin telemetría ni cuentas: todo queda en tu equipo ([PRIVACY.md](PRIVACY.md)).
- Diseñada asumiendo que la red es hostil: ver el modelo de amenazas en [SECURITY.md](SECURITY.md).
- Cada cambio pasa por tests (con fuzzing de los parsers DHCP y DNS), CodeQL y auditoría de dependencias; cada build trae SHA-256, SBOM (SPDX) y atestación de procedencia verificable con `gh attestation verify`.
- Para reportar una vulnerabilidad: [reporte privado](https://github.com/piogaretto/ipdash/security/advisories/new).

## Licencia

[MIT](LICENSE)

## Publicar una versión

1. Actualizá `<Version>` (y si querés `<ReleaseLabel>`, por ejemplo `beta.1`) en `src/IpDash.App/IpDash.App.csproj` y agregá la sección en [CHANGELOG.md](CHANGELOG.md).
2. Subí el cambio a `main`. Si esa versión todavía no tiene tag, el CI crea el tag `vX.Y.Z[-label]` y la release (con label sale como pre-release). También se puede publicar subiendo el tag a mano.
3. GitHub Actions compila, prueba y publica la release con el `.exe`, el `.msix`, el SBOM, los checksums y la atestación.
