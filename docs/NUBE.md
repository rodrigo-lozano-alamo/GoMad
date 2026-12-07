# Migración a la nube (Firebase / Google Cloud)

El código ya está preparado: el servidor guarda los datos a través de interfaces (`IOrderStore`, `IContactStore`,
`ISessionStore`, en `GoMad.Server/Almacenamiento/`) con dos implementaciones:

| | `Json` (hoy) | `Firestore` (nube) |
|---|---|---|
| Dónde | `GoMad.Server/datos/*.json` | Base de datos Firestore de un proyecto de Firebase |
| Sesiones de voluntarios | En memoria (se pierden al reiniciar) | En Firestore (sobreviven a reinicios y a varias instancias) |
| Para | Desarrollo, un solo servidor | Producción |

Se elige con **una línea** de configuración: `"Almacenamiento": { "Proveedor": "Firestore" }`.

## Arquitectura propuesta

```
 App (Android/iOS) ─┐
                    ├──HTTPS──▶  Cloud Run (contenedor con GoMad.Server)  ──▶  Firestore
 Web (navegador)  ──┘            · API de pedidos y voluntarios                 (pedidos, contactos, sesiones)
                                 · versión web (wwwroot)                    ──▶  API de Claude (opcional)
```

- **Firebase/Firestore** solo para los datos. La app **no** habla con Firestore directamente: todo pasa por el
  servidor, que valida, limita peticiones y comprueba municipios. `firestore.rules` bloquea cualquier acceso de
  clientes.
- **Cloud Run** ejecuta el servidor (`GoMad.Server/Dockerfile`). Se apaga solo cuando no hay tráfico.
- Región recomendada: **europe-southwest1 (Madrid)** o **europe-west1**, para que los datos personales se queden en
  la UE (RGPD).

## Pasos (cuando haya cuenta)

### 1. Crear el proyecto
1. [console.firebase.google.com](https://console.firebase.google.com) → *Añadir proyecto* (p. ej. `gomad-produccion`).
   Plan **Blaze** (pago por uso; con poco tráfico el coste es de unos céntimos o nada). Pon una **alerta de
   presupuesto** en Google Cloud.
2. *Firestore Database* → *Crear base de datos* → modo **producción** → ubicación en Europa (no se puede cambiar).
3. Publica las reglas: `firebase deploy --only firestore:rules` (con la CLI de Firebase) o copia `firestore.rules`
   en la consola.
4. *Opcional pero recomendado*: en Google Cloud → Firestore → *TTL*, crea una política sobre la colección
   `sesionesVoluntarios`, campo `expiresAt`, para que se borren solas las sesiones caducadas.

### 2. Probar Firestore en el PC antes de subir nada
```powershell
# Con el emulador de Firebase (no toca la nube ni cuesta nada):
firebase emulators:start --only firestore          # puerto 8081 (firebase.json); el servidor usa el 8080
$env:Almacenamiento__Proveedor = "Firestore"
$env:Almacenamiento__Firestore__ProyectoId = "gomad-pruebas"
$env:Almacenamiento__Firestore__Emulador = "localhost:8081"
dotnet run --project GoMad.Server
```
Con la base de datos real en lugar del emulador, inicia sesión una vez con
`gcloud auth application-default login` y deja `Emulador` vacío.

### 3. Copiar los datos actuales
```powershell
$env:Almacenamiento__Firestore__ProyectoId = "gomad-produccion"
dotnet run --project GoMad.Server -- migrar-a-firestore
```
Copia `datos/pedidos.json` y `datos/contactos.json`. Se puede repetir sin miedo: no duplica nada.

### 4. Desplegar el servidor en Cloud Run
```powershell
gcloud run deploy gomad-servidor `
  --source . `
  --region europe-southwest1 `
  --allow-unauthenticated `
  --set-env-vars "Almacenamiento__Proveedor=Firestore,Almacenamiento__Firestore__ProyectoId=gomad-produccion,Proxy__ConfiarEnProxyDeLaNube=true" `
  --set-secrets "IA__ClaveApi=anthropic-api-key:latest"     # solo si se activa Claude
```
(`--source .` usa el `Dockerfile`; si pide la ruta, `GoMad.Server/Dockerfile`.)

La cuenta de servicio de Cloud Run necesita el rol **Cloud Datastore User** para leer y escribir en Firestore.
No hace falta ningún fichero de credenciales: en Cloud Run se usa la identidad del servicio.

### 5. Voluntarios y municipios en la nube
No se suben en `appsettings.json` (el repositorio es público). Opciones:
- Un secreto con un `appsettings.Production.json` montado como fichero, o
- Variables de entorno: `Municipios__79929__Nombre`, `Municipios__79929__CodigosPostales__0`,
  `Voluntarios__0__Usuario`, `Voluntarios__0__Contrasena` (el hash), `Voluntarios__0__Municipios__0`…

### 6. Apuntar la app y la web
- App: `ProductionApiUrl` en `MiPrimerProyecto/AppConfig.cs` → `https://<url-de-cloud-run>/pedidos`.
- Web: no hace falta tocar nada, la sirve el propio servidor en la URL de Cloud Run.
- Dominio propio (`api.gomad.es`): *Cloud Run → Gestionar dominios personalizados*.

## Notas

- **Índices**: las consultas actuales no necesitan índices compuestos. Si un día se filtra por código postal en la
  propia consulta, Firestore dará un enlace para crear el índice que falte.
- **Copias de seguridad**: activad las copias programadas de Firestore (*Disaster recovery → Backups*).
- **Coste**: Firestore cobra por lectura y escritura. La lista de voluntarios lee todos los pedidos pendientes cada
  vez; con cientos de pedidos pendientes conviene filtrar por código postal (ver `FirestoreOrderStore.GetAllAsync`).
- **Sin probar todavía contra un Firestore real**: compila y sigue la API oficial, pero el primer paso al tener
  cuenta es el punto 2 (emulador) y repasar crear pedido, entregar, contactos e inicio de sesión.
