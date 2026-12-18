# Cambios

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/). Versiones según [SemVer](https://semver.org/lang/es/).

## [0.11.1]

### Interfaz
- Adaptadores más compacto para que entre más en pantalla: tarjetas de adaptador, opciones Automática/IP fija, campos, DNS y botones más chicos y con menos espacio entre bloques. Los DNS quedan en una sola fila y la ayuda de la IP pasa a un tooltip.

## [0.11.0]

### Interfaz
- **Cambiar IP** pasa a ser lo principal de Adaptadores, justo debajo de los adaptadores: dos opciones grandes y claras ("Automática (DHCP)" o "IP fija") con una explicación de cuándo usar cada una, campos más grandes y la línea "Ahora:" con la IP actual.
- DNS con un clic: Automático, Cloudflare, Google, Quad9 o Personalizado (los campos aparecen solo para Personalizado).
- Botón "Aplicar cambios" más grande y Enter para aplicar. Deshacer queda en el mismo bloque.
- Los detalles técnicos del adaptador (gateway, DNS, MAC, velocidad) quedan plegados al final.
- Nombres accesibles para lectores de pantalla en las opciones y los campos de IP.

## [0.10.0]

### Interfaz
- La rueda del mouse scrollea en toda la app: mueve la lista o tabla que está bajo el puntero y, cuando llega al final, sigue con la página.
- **Adaptadores de red** renovado: los adaptadores se eligen como tarjetas; el seleccionado se muestra con su IP en grande, estado, modo y tipo, y fichas con gateway, DNS, MAC y velocidad. Perfiles rápidos como botones y un solo bloque "Cambiar configuración" con Automática/Manual, DNS plegado y Aplicar.

## [0.9.0]

### Actualizaciones
- Botón **Buscar actualizaciones** (al lado de la versión, abajo en el menú). Si hay una release más nueva, la descarga de GitHub, la verifica (SHA-256 publicado y atestación de procedencia del repositorio), reemplaza el `.exe` y reinicia IpDash solo.
- Solo se conecta cuando tocás el botón. La versión de Microsoft Store se actualiza desde la Store.

## [0.8.0]

### Servidor DHCP
- Al **detener** el servidor, el adaptador vuelve a como estaba antes de que IpDash le pusiera la IP del servidor (por ejemplo, automática por DHCP, o su IP fija anterior). También al salir de IpDash.
- Si IpDash se cerró de golpe con el servidor andando, lo restaura la próxima vez que se abre.
- Solo restaura si el adaptador sigue con la IP que puso IpDash: si la cambiaste a mano, la respeta.
- Se puede desactivar en *Avanzado → Opciones avanzadas → Restaurar el adaptador al detener*.

## [0.7.0]

### Servidor DHCP: modo básico
- Nuevo selector **Básico / Avanzado** (se recuerda). Básico es el predeterminado.
- En **Básico** solo elegís la placa de red, la IP del servidor y el rango. Máscara, gateway, DNS (8.8.8.8 y 1.1.1.1), duración (24 h) y detección de conflictos se completan solos, y el rango se sugiere a partir de la IP del servidor. Un resumen muestra lo que se va a usar.
- Si la placa no tiene IP, se propone 192.168.50.1.
- **Iniciar** ahora se encarga de todo: si la placa todavía no tiene la IP del servidor, ofrece ponérsela (con confirmación), espera a que Windows la active y arranca el servidor. Funciona en los dos modos.

## [0.6.0]

### Interfaz
- Lo que no se toca seguido queda plegado y se abre con un clic:
  - **Servidor DHCP:** a la vista solo la interfaz y el rango. Máscara, gateway y DNS; opciones avanzadas (duración, dominio, detección de conflictos) y reservas van en secciones desplegables que muestran un resumen de su contenido.
  - **Adaptadores:** los campos de IP fija solo aparecen en modo manual; los DNS y "Guardar como perfil" quedan plegados.
  - **Escáner:** opciones del escaneo plegadas; copiar IP/MAC y reservar pasan al botón "Más" y al clic derecho.
  - **Diagnóstico:** cantidad de pings, saltos y servidor DNS en "Opciones".
- Si hay un error en una sección plegada, se despliega sola.

## [0.5.0]

### Interfaz
- Más compacta: se usa cómoda sin maximizar (ventana inicial 1000×660, mínimo 720×500).
- El menú lateral se pliega a íconos cuando la ventana es angosta.
- Los leases pasan a estar dentro de **Servidor DHCP**, en la pestaña *Leases* junto a *Configuración*, con un contador de equipos activos. Al iniciar el servidor se muestra esa pestaña.
- El formulario del servidor DHCP ocupa menos: rango, máscara y gateway en una sola fila; DNS, duración y dominio en otra.
- Animaciones suaves: transición entre secciones y pestañas, indicador del servidor que late mientras está activo y avisos de la bandeja que aparecen y se van con un fundido. Respetan la opción de Windows de desactivar animaciones.
- Los campos de IP y máscara se marcan en rojo mientras lo escrito no es válido, con un ejemplo en el tooltip.
- Diálogos con estilo Fluent en lugar de los cuadros clásicos de Windows; los botones dicen qué hacen ("Borrar todo", "Aplicar igual").
- Confirmación antes de eliminar un perfil. Reservar una IP desde Leases muestra un aviso en la página en vez de una ventana.
- Atajos: Ctrl+1…6 para cada sección, F5 para actualizar adaptadores y leases.

### Seguridad
- El `.exe` ya no descomprime sus librerías nativas en `%TEMP%` (escribible sin ser administrador): las pone en `%ProgramData%\IpDash\runtime`, protegida, antes de cargarlas. Evita que un programa sin privilegios use IpDash para ganar permisos de administrador.
- Las llamadas nativas solo cargan DLL de System32.
- Acciones de GitHub fijadas por hash de commit.
- Política de mitigación de Windows: sin DLL desde la red ni de integridad baja; DLL de Windows primero desde System32.
- La descarga de la lista del IEEE rechaza redirecciones fuera de `ieee.org`/HTTPS y no usa cookies.
- Los textos externos pierden caracteres invisibles (bidi, ancho cero) que podrían disfrazarlos.
- OpenSSF Scorecard semanal.

## [0.4.0]

Primera versión pública (beta).

### Servidor DHCP
- Rango, máscara, gateway, DNS, dominio, duración del lease y reservas por MAC.
- Tabla de leases en vivo, reservar una IP desde un lease y registro de DISCOVER/OFFER/REQUEST/ACK.
- Detección de conflictos por ping antes de ofrecer una IP; regla del Firewall de Windows automática.
- Botón para poner la IP fija del servidor en el adaptador y sugerencia de rango.

### Cambio de IP
- IP fija o DHCP, máscara, gateway y DNS por adaptador.
- Perfiles de un clic, "Volver a DHCP", "Deshacer", autocompletado de máscara/gateway, DNS predefinidos y aviso si la IP ya está en uso.
- Ícono en la bandeja para cambiar de perfil sin abrir la ventana.

### Herramientas
- Escáner de red: ping + ARP, nombre, MAC, fabricante (lista IEEE opcional), latencia y puertos comunes; exportar a CSV.
- Diagnóstico: ping, traceroute, consulta DNS contra cualquier servidor y test de puertos TCP.

### Interfaz
- Diseño Fluent (Windows 11) con tema claro/oscuro automático.
- Español e inglés.

### Seguridad
- Toda entrada de red tratada como no confiable, con límites y fuzzing de los parsers DHCP y DNS.
- Validación estricta de IP antes de `netsh`, herramientas del sistema por ruta absoluta, carpeta de datos solo para administradores.
- CodeQL, Dependabot, auditoría de dependencias, SBOM, checksums y atestación de procedencia en cada build.
- Ver [SECURITY.md](SECURITY.md).

[0.11.1]: https://github.com/piogaretto/ipdash/releases/tag/v0.11.1-beta.1
[0.11.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.11.0-beta.1
[0.10.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.10.0-beta.1
[0.9.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.9.0-beta.1
[0.8.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.8.0-beta.1
[0.7.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.7.0-beta.1
[0.6.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.6.0-beta.1
[0.5.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.5.0-beta.1
[0.4.0]: https://github.com/piogaretto/ipdash/releases/tag/v0.4.0-beta.2
