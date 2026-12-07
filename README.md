# GoMad

App móvil (.NET MAUI) para que **personas mayores o con movilidad reducida** pidan **hablando** que les lleven
a casa la compra (incluidos productos de farmacia sin receta). Un **voluntario** recibe el pedido y lo entrega **en la dirección de esa persona**.

```
 Persona (app)                      Servidor (GoMad.Server)               Voluntario (misma app)
 ─────────────                      ───────────────────────               ──────────────────────
 Dice su pedido ──POST /pedidos──▶  comprueba zona y productos ◀──GET──  ve disponibles (solo lista y CP)
 (sin internet: se guarda y         guarda pedido + dirección  ◀─aceptar─ 🙋 «Lo llevo yo» → ve los datos
  se reenvía solo)                                             ◀──PATCH─ 🗺 Cómo llegar · 📞 Llamar · ✔ Entregado
 Ve el estado y quién lo lleva ◀─── /pedidos/estado
```

## Funciones

La **app** (MAUI, para Android) y la **versión web** (`GoMad.Server/wwwroot`, para probar en el ordenador) tienen
las mismas funciones y avanzan a la par: cualquier cambio en una se hace también en la otra.

| Pantalla | Qué hace |
|---|---|
| **Carga** (`LoadingPage`) | Muestra el logo y decide si abrir el registro o la pantalla principal. |
| **Tus datos** (`SetupPage`) | Primera vez: nombre, teléfono, código postal, calle y aceptación de privacidad. Pide permiso para el micrófono. Abajo, **«Soy voluntario»** (solo aquí, antes de registrarse). También sirve para editar los datos («Mis datos»), ya sin privacidad ni acceso de voluntarios. |
| **Principal** (`MainClientPage`) | Muestra la dirección de entrega. Micrófono con transcripción en directo, editor, «Escuchar», «Borrar», «Enviar pedido» (la confirmación muestra la dirección), «Mis pedidos anteriores» y «Llamar para pedir ayuda». Al terminar de hablar, el servidor **interpreta** lo dicho (ver abajo). |
| **Mis pedidos** (`MyOrdersPage`) | Historial de este teléfono con el estado de cada pedido (pendiente, lo lleva X, entregado, cancelado), «Cancelar» (mientras nadie lo haya aceptado) y «Pedir lo mismo otra vez». |
| **Contactos de emergencia** (`EmergencyContactsPage`) | La persona ve su código GoMad (para dictarlo o enviarlo) y acepta, rechaza o quita a quien quiere ser su contacto. |
| **Soy contacto de emergencias** (`ContactRequestPage`) | Un familiar o vecino, sin registrarse, pide ser contacto con el código GoMad de la persona y ve si le ha aceptado. |
| **Acceso de voluntarios** (`VolunteerLoginPage`) | Usuario, contraseña y código del municipio. La sesión (12 h) se guarda cifrada en el teléfono. |
| **Voluntarios** (`VolunteerPage`) | Pedidos disponibles de su municipio (solo la lista y el CP) con «Lo llevo yo»; los suyos, con nombre, dirección, piso y contactos de emergencia: «Cómo llegar», «Llamar», «Entregado en mano», «Problema en la entrega» (protocolo guiado: 112, llamar a la persona, a sus contactos y al coordinador) y «Ya no puedo llevarlo». Arriba, pedidos entregados y horas de voluntariado. |

### Interpretación del pedido (IA)

Cuando la persona termina de hablar, el servidor decide si de verdad quería pedir algo o ha pulsado el botón sin
querer («ay, me he equivocado», «nada», un saludo), separa los productos y prepara la frase que se le lee en voz
alta. Hoy lo hace con **reglas sencillas y gratis**; con la clave de la API de Claude se activa la **IA** sin tocar
código. La persona siempre revisa y confirma antes de enviar. Detalles: [docs/IA.md](docs/IA.md).

### Pedidos sin internet

Si el envío falla, el pedido se guarda como pendiente y se reenvía solo: al volver la conexión, al volver a la app
y al abrir la pantalla principal (que avisa cuando se ha enviado). El servidor no duplica pedidos reenviados.

### Acceso de voluntarios

Cada voluntario entra (Menú → «Soy voluntario», en la pantalla de bienvenida) con:
- el **usuario** y la **contraseña** que le da GoMad (p. ej. `voluntariogomad1@gmail.com`), y
- el **código de su municipio**: 5 cifras elegidas al azar por GoMad (Galapagar es `80634`; **no es el código
  postal**, para que no lo adivine cualquiera).

Solo ve, y solo puede marcar como entregados, los pedidos de los códigos postales de ese municipio. La sesión dura
12 horas y se recuerda en el navegador hasta «Cerrar sesión». Con 2 o más pedidos aparece **«Ver ruta para
entregar los N pedidos»**: abre Google Maps desde donde está el voluntario, con las paradas ordenadas por código
postal, calle y número (Google admite 10 paradas por enlace).

Al registrarse, la persona solo puede usar un código postal en el que haya voluntarios (si no, su pedido no lo
vería nadie).

**Cuentas de prueba** (`appsettings.Development.json`, contraseña `1234asdfASDF`):

| Usuario | Municipios |
|---|---|
| `voluntariogomad1@gmail.com` (Lucía), `voluntariogomad2@gmail.com` (Carlos), `voluntariogomad4@gmail.com` (Javier), `voluntariogomad5@gmail.com` (Ana) | `80634` — Galapagar (CP 28260 y 28420) |
| `voluntariogomad3@gmail.com` (Marta, **menor de edad**: no ve pedidos con alcohol) | `80634` — Galapagar |

Solo existe **Galapagar** (`80634`), el municipio del piloto, también en desarrollo: no se puede registrar a nadie
ni hacer pedidos con otro código postal.

**Dar de alta un voluntario o un municipio**: en `appsettings.json` (secciones `Municipios` y `Voluntarios`, ver
`GoMad.Server/Volunteers.cs`). La contraseña se guarda como hash, que se calcula con
`dotnet run --project GoMad.Server -- hash-contrasena "LaContraseña"`. Hay que reiniciar el servidor.

En la **versión web** (`GoMad.Server/wwwroot`) hay un **Menú** desplegable arriba a la derecha:
- **Sin registrar** (pantalla de bienvenida): «Soy voluntario» y «Soy contacto de emergencias».
- **Con la persona registrada**: solo «Mis datos», «Mis contactos de emergencia», «Mis pedidos» y «Avisos por voz».
  Voluntario y contacto no aparecen, para que una persona mayor no entre ahí por error.

Todas las pantallas menos la de inicio tienen **«← Volver»** (también funciona el botón atrás del móvil) y vuelven
siempre a la pantalla de hacer pedidos. Con la persona registrada, GoMad se abre **siempre** en esa pantalla.
Accesos directos (solo en dispositivos sin registrar): `/#voluntarios` y `/#contacto`.

### Contactos de emergencia (app y web)

1. Cada persona tiene un **identificador GoMad** de 8 letras y números, p. ej. `7KQ4-X9PA` (Menú → «Mis contactos
   de emergencia»). Hay unos 850.000 millones de combinaciones: no se puede adivinar probando, como pasaría con un
   teléfono. No usa 0/O ni 1/I/L para que no se confundan al dictarlo.
2. Un familiar o vecino abre GoMad en su dispositivo → Menú → «Soy contacto de emergencias» y escribe su nombre,
   su teléfono y ese identificador (da igual mayúsculas, espacios o guiones).
3. La persona ve la solicitud en su pantalla principal y la acepta o la rechaza. El familiar ve el estado.
4. Los voluntarios ven los contactos aceptados en cada pedido de esa persona, con botón para llamarles.

Se guarda en `datos/contactos.json`. Las claves de cada persona y de cada solicitud solo se guardan como hash.

### Voz en la versión web

- **Transcripción**: la hace el navegador (Web Speech API). En Chrome y Edge el audio se envía a los servidores
  de Google o Microsoft para convertirlo en texto; en Safari, a los de Apple. Necesita internet y no funciona en Firefox.
- Al terminar de hablar, GoMad **lee en voz alta lo que ha entendido** («He entendido: …») con la voz sintética del
  dispositivo (la más natural que tenga). «Escuchar» lo vuelve a leer, y el voluntario tiene «Escuchar pedido».
- Los **avisos por voz** se pueden apagar desde el menú. No se graba ni se guarda el audio de la persona.

### Accesibilidad (criterios de diseño)

- Texto base de 20 y nunca menor de 18; respeta el tamaño de letra del sistema.
- Botones de al menos 64 de alto; foco visible para teclado o acceso por interruptor.
- Contraste WCAG AA en todas las combinaciones de color (ver `Resources/Styles/Colors.xaml`).
- Etiquetas `SemanticProperties` en todos los controles para lectores de pantalla.
- Confirmación antes de acciones importantes (enviar, borrar, llamar, entregar) y respuesta por voz y vibración.

## Estructura

```
GoMad.sln
firebase.json, firestore.rules    Configuración de Firebase (emulador y reglas: ningún cliente accede directamente)
docs/                             IA.md · NUBE.md (Firebase/Cloud Run) · PUBLICACION.md (tiendas) · legal/ (RGPD, voluntariado)
imagenes/                         Logo original
GoMad.Server/                     Servidor de pedidos (ASP.NET Core, API mínima)
├── Program.cs                    Endpoints, elección de almacenamiento e IA, límite de peticiones
├── Dockerfile                    Imagen para la nube (Cloud Run…)
├── Volunteers.cs                 Cuentas de voluntario, municipios y sesiones
├── Contacts.cs                   Contactos de emergencia (modelos) e identificador GoMad
├── Order.cs                      Modelo, validación y ciclo del pedido (aceptar, soltar, entregar, cancelar)
├── Reglas/                       Productos excluidos y alcohol, horario de reparto, tarifa e importe máximo
├── Ia/                           Interpretación de pedidos: reglas (hoy) y Claude (con clave de API)
├── wwwroot/                      Versión web + privacidad.html, aviso-legal.html, borrar-datos.html
└── Almacenamiento/               Interfaces + ficheros JSON (hoy) o Firestore (nube) + migración
MiPrimerProyecto/                 App MAUI (namespace GoMad)
├── AppConfig.cs                  ⚙ Ajustes: teléfono de ayuda, URL del servidor, idioma, país
├── App.xaml(.cs)                 Arranque, tema claro, reenvío de pendientes al volver internet
├── *Page.xaml(.cs)               Pantallas (ver tabla)
├── Services/
│   ├── UserProfile.cs            Datos de la persona (Preferences) y validación
│   ├── Api.cs                    Cliente HTTP común y clave secreta del dispositivo
│   ├── OrderService.cs           Envío, cola de pendientes, historial local, estado y cancelación
│   ├── VolunteerService.cs       Pedidos, aceptar/soltar/entregar, incidencias y sesión de voluntario
│   ├── ContactService.cs         Código GoMad y contactos de emergencia
│   ├── Speaker.cs                Lectura en voz alta (TextToSpeech)
│   └── HelpCall.cs               Llamada de ayuda con confirmación
├── Resources/Styles/             Colores y estilos accesibles
└── Platforms/                    Permisos y arranque por plataforma
```

## Servidor

| Método | Ruta | Quién | Qué hace |
|---|---|---|---|
| `POST` | `/pedidos/interpretar` | App de la persona | `{"texto"}` → `{"tipo": "pedido"|"no_es_pedido"|"dudoso", "productos", "textoCorregido", "respuesta", "motor", "importeEstimado", "excluidos", "contieneAlcohol"}`. No guarda nada. |
| `POST` | `/pedidos` | App de la persona | Crea un pedido (201 `{id, estado, mensajeEntrega}`). Si ya existía ese `id`, 200 sin duplicar. Datos inválidos: 400. Zona no servida o producto excluido: 422 `{"error": "zona"|"excluidos", "mensaje"}`. |
| `POST` | `/pedidos/estado` | App de la persona 🗝 | `{"ids"}` → estado de cada pedido y nombre del voluntario que lo lleva. |
| `POST` | `/pedidos/{id}/cancelar` | App de la persona 🗝 | Solo mientras ningún voluntario lo haya aceptado (si no, 409). |
| `POST` | `/pedidos/borrar` | App de la persona 🗝 | «Borrar mis datos»: borra todos sus pedidos. |
| `GET` | `/pedidos` | Voluntarios 🔑 | Los suyos (con datos de entrega) y los disponibles de su municipio (sin datos personales; los menores no ven los que llevan alcohol). `?todos=true` incluye los entregados. |
| `POST` | `/pedidos/{id}/aceptar` | Voluntarios 🔑 | «Lo llevo yo». El primero se lo queda; los demás reciben 409. Menor con alcohol: 403. |
| `POST` | `/pedidos/{id}/soltar` | Voluntarios 🔑 | «Ya no puedo llevarlo»: vuelve a estar disponible. |
| `PATCH` | `/pedidos/{id}` | Voluntarios 🔑 | `{"delivered": true}` marca como entregado (`false` lo deshace). |
| `POST` | `/pedidos/{id}/incidencia` | Voluntarios 🔑 | `{"tipo": "emergencia"|"no_abre"|"sin_localizar"|"otra", "nota"}`: queda anotada en el pedido. |
| `GET` | `/voluntarios/resumen` | Voluntarios 🔑 | Pedidos entregados, horas de voluntariado y teléfono del coordinador. |
| `POST` | `/voluntarios/sesion` | Voluntarios | `{"usuario","contrasena","municipio"}` → `{"token", "nombre", "nombreMunicipio", "telefonoCoordinador", …}`. Error: 401 `{"error":"credenciales"|"municipio"}`. |
| `DELETE` | `/voluntarios/sesion` | Voluntarios 🔑 | Cierra la sesión. |
| `GET` | `/zonas/{cp}` | Registro | `{"servida": true|false, "municipio", "mensaje"}`: si GoMad reparte en ese código postal. |
| `DELETE` | `/contactos/beneficiarios/{id}` | Web de la persona | Cabecera `X-Beneficiary-Token`: borra su identificador GoMad, sus contactos y sus pedidos. |

🔑 = cabecera `Authorization: Bearer <token>` con el token del inicio de sesión; si no vale, 401.
🗝 = cabecera `X-Client-Key` con la clave secreta que genera y guarda el teléfono de la persona (el servidor solo
guarda su hash). Las reglas de negocio están en [docs/REGLAS-DE-NEGOCIO.md](docs/REGLAS-DE-NEGOCIO.md).
Límite por IP: 10 pedidos/minuto, 20 interpretaciones/minuto, 5 inicios de sesión/minuto y 60 peticiones de
voluntario/minuto (después, 429).

```json
{
  "id": "3f2b…", "createdAt": "2026-11-19T10:15:00Z",
  "text": "Una barra de pan y un litro de leche",
  "name": "Carmen López", "phone": "612 345 678",
  "postalCode": "28001", "street": "Calle Mayor 5, 2ºB",
  "delivered": false, "deliveredAt": null
}
```

Configuración (`appsettings.json` o variables de entorno):

| Clave | Qué es |
|---|---|
| `Municipios` | Código de municipio (5 cifras al azar) → `Nombre` y `CodigosPostales` (una entrada de menos de 5 cifras vale como prefijo). |
| `Municipios:*:TelefonoCoordinador`, `Horario` | Teléfono del coordinador de voluntarios y horario de reparto (por defecto, lunes a sábado de 9:00 a 20:00). |
| `Voluntarios` | Lista de `Usuario`, `Contrasena` (hash), `Nombre`, `MayorDeEdad` y `Municipios` en los que reparte. |
| `DataDirectory` | Carpeta de `pedidos.json` y `contactos.json` (almacenamiento `Json`). Por defecto `GoMad.Server/datos`. |
| `Almacenamiento` | `Proveedor`: `Json` (por defecto) o `Firestore` (+ `Firestore:ProyectoId`). Ver [docs/NUBE.md](docs/NUBE.md). |
| `IA` | `Proveedor`: `Reglas` (por defecto) o `Claude` (+ `Modelo`). La clave va en la variable de entorno `IA__ClaveApi`, nunca en el fichero. Ver [docs/IA.md](docs/IA.md). |
| `Pagos` | Importe máximo por pedido (200 €) y tarifa: pasarela (1,5 % + 0,25 €), mantenimiento (0,50 €) y margen de la reserva. Se usará con Stripe. |
| `Privacidad` | Días que se guardan los pedidos (0 = mientras la persona use GoMad) y las solicitudes de contacto rechazadas. |
| `Proxy:ConfiarEnProxyDeLaNube` | `true` en Cloud Run y similares, para que el límite de peticiones sea por persona. |

## Compilar y ejecutar

Requisitos: .NET SDK 10 y los workloads de MAUI (`dotnet workload install maui-android maui-windows`).

```powershell
# 1. Servidor (http://localhost:8080)
dotnet run --project GoMad.Server

# 2. App, apuntando al servidor: en AppConfig.cs pon DevelopmentApiUrl =
#      "https://<tu-tunel>/pedidos"      (túnel, ver abajo)
#      "http://localhost:8080/pedidos"   (Windows)
#      "http://10.0.2.2:8080/pedidos"    (emulador de Android)
dotnet build MiPrimerProyecto -f net10.0-windows10.0.19041.0
dotnet build MiPrimerProyecto -f net10.0-android -t:Run
```

Con la URL vacía la app funciona en **modo de prueba**: los pedidos se quedan en el propio teléfono y la
pantalla de voluntarios muestra los de ese teléfono, sin iniciar sesión. Las compilaciones Release (las de las
tiendas) usan `ProductionApiUrl`.

### Exponer el servidor con un túnel (puerto 8080)

1. Arranca el servidor: `dotnet run --project GoMad.Server` (escucha en `http://localhost:8080`).
2. En la extensión del túnel, reenvía el **puerto 8080**. Para que el móvil entre sin iniciar sesión, pon la
   visibilidad del puerto en **Public**.
3. Abre en el navegador la URL HTTPS que te da: debe responder «GoMad: servidor de pedidos funcionando.»
4. Pon esa URL terminada en `/pedidos` en `AppConfig.DevelopmentApiUrl` y recompila la app. Al ser HTTPS, funciona
   en un móvil de verdad sin tocar `network_security_config.xml`.

La app ya envía `X-Tunnel-Skip-AntiPhishing-Page` (salta la página de aviso de los túneles de VS Code) y el
servidor toma la IP real de `X-Forwarded-For`, así que el límite de peticiones sigue siendo por persona.

⚠ Con `dotnet run` el servidor arranca en modo Development, con las cuentas de prueba (contraseña `1234asdfASDF`).
Si el túnel es público, cambia esas contraseñas: cualquiera que las conozca verá los pedidos de ese municipio.

Un **móvil de verdad** no puede usar `localhost` ni `10.0.2.2`, y Android bloquea `http://` hacia otras
direcciones. Para probar con un móvil usa el túnel de arriba o publica el servidor con HTTPS (o añade la IP del PC
en `Platforms/Android/Resources/xml/network_security_config.xml` y arráncalo con `--urls http://0.0.0.0:8080`).

iOS y Mac Catalyst solo se compilan en un Mac. Desde Windows (emparejado con un Mac) hay que añadir
`-p:IncludeApple=true` y tener instalados los workloads `ios` y `maccatalyst`.

El reconocimiento de voz usa el del propio sistema (CommunityToolkit.Maui `SpeechToText`). En Android
necesita los servicios de voz de Google; en el emulador puede no estar disponible.

## Pendiente antes de publicar

La lista completa (cuentas, firma, privacidad, ficha de la tienda) está en [docs/PUBLICACION.md](docs/PUBLICACION.md).
Lo principal:

- [ ] **Servidor en la nube** con HTTPS y Firestore ([docs/NUBE.md](docs/NUBE.md)), su URL en
      `ProductionApiUrl` y voluntarios reales con contraseñas propias.
- [ ] **Teléfono de ayuda real** en `HelpPhoneNumber`.
- [ ] **Legal y privacidad**: la política, el aviso legal y la página de borrado ya están en `wwwroot/`. Hay que
      rellenar los datos de la entidad, revisarlos y preparar los documentos internos (registro de
      actividades, evaluación de impacto, acuerdos con los voluntarios, seguro). Ver [docs/legal/README.md](docs/legal/README.md).
- [ ] **Método de pago**: la opción del menú solo muestra «en desarrollo».
- [ ] **Asignación de pedidos**: dos voluntarios pueden ir a por el mismo pedido. Un estado «Lo llevo yo»
      evitaría viajes dobles.
- [ ] **Pruebas automáticas**: no hay proyecto de tests. Lo primero: `UserProfile.Validate`/`FormatPhone`
      y los endpoints del servidor (con `WebApplicationFactory`; `Program` ya es accesible para ello).
