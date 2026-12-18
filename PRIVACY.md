# Política de privacidad de IpDash

IpDash no recopila, envía ni comparte datos personales.

- No tiene telemetría, analíticas ni anuncios.
- La configuración, los perfiles de red y la tabla de leases DHCP (direcciones MAC, IP y nombres de equipo
  de tu red local) se guardan solo en tu equipo, en `%ProgramData%\IpDash\`. Podés borrarlos eliminando esa carpeta.
- El servidor DHCP solo responde en la red local del adaptador que elijas.
- El escáner de red solo envía ping, consultas ARP, búsquedas de nombre y (si lo activás) intentos de conexión TCP
  a las direcciones del rango que vos escribís. Los resultados no se guardan salvo que los exportes.
- La lista de fabricantes (para mostrar la marca según la MAC) se descarga del sitio público del IEEE
  (`standards-oui.ieee.org`) solo si tocás "Descargar lista de fabricantes", y queda guardada en tu equipo.
- "Buscar actualizaciones" consulta la API pública de GitHub (`api.github.com`) y, si aceptás, descarga la nueva
  versión desde GitHub. Solo ocurre cuando tocás el botón; no se envía ningún dato tuyo más allá de la conexión.

Consultas: abrí un issue en <https://github.com/piogaretto/ipdash/issues>.
