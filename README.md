# YBackup

Aplicación de escritorio para crear, programar y restaurar copias de seguridad desde Windows. YBackup reúne en una interfaz WinUI la protección de archivos y carpetas, la exportación de datos de SQL Server y MySQL, la gestión de destinos y el registro de actividad.

> Proyecto en desarrollo. Algunas integraciones —como la conexión directa con OneDrive o Google Drive— requieren configuración OAuth propia y todavía no se incluyen como flujo de autenticación integrado.

## Funciones

- **Archivos y carpetas:** crea copias comprimidas en ZIP o en el contenedor sin compresión de YBackup.
- **Compresión:** elige entre guardar sin comprimir, modo rápido, equilibrado o máximo.
- **Protección ZIP:** cifra las entradas con AES-256 mediante contraseña.
- **Bases de datos:** exporta datos de tablas de SQL Server y MySQL a sentencias SQL, que después se guardan en la copia.
- **Copias completas y diferenciales:** genera una copia completa y luego almacena los cambios detectados. La restauración diferencial requiere conservar la copia completa base.
- **Programación:** registra tareas periódicas en el Programador de tareas de Windows.
- **Scripts:** ejecuta scripts PowerShell, CMD o BAT antes y después de una tarea programada y registra sus resultados.
- **Retención:** configura cuántas copias conservar; se protege la copia completa necesaria para restaurar una diferencial retenida.
- **Destinos:** guarda en disco o en carpetas sincronizadas por los clientes oficiales de OneDrive o Google Drive.
- **Restauración:** explora los ficheros de un archivo, permite elegir elementos y recuperarlos en una carpeta.
- **Actividad:** conserva eventos y errores en un registro JSONL y permite exportarlos. La opción de correo abre un borrador para que adjuntes el archivo exportado.
- **Interfaz:** navegación lateral contraíble y temas claro, oscuro y del sistema, con controles WinUI.

## Tecnologías

| Tecnología | Uso |
| --- | --- |
| C# y .NET 10 | Lenguaje y plataforma de la aplicación |
| WinUI 3 y Windows App SDK | Interfaz nativa de escritorio para Windows |
| CommunityToolkit.Mvvm | Herramientas de soporte para aplicaciones WinUI |
| Microsoft.Data.SqlClient | Acceso a SQL Server |
| MySqlConnector | Acceso a MySQL |
| SharpZipLib | ZIP con cifrado AES |
| Programador de tareas de Windows | Ejecución recurrente de copias |

## Requisitos

- Windows 10 versión 1809 (build 17763) o posterior.
- SDK de .NET 10.
- Visual Studio con las herramientas de desarrollo de aplicaciones de Windows y WinUI 3 para compilar y ejecutar desde el entorno de desarrollo.
- Acceso a los servidores y credenciales correspondientes si se van a respaldar bases de datos.
- Cliente de sincronización de OneDrive o Google Drive instalado si se desea usar una carpeta sincronizada como destino.

## Compilar

Abre `YBackup.slnx` en Visual Studio y compila el proyecto `YBackup`. También puedes compilar desde PowerShell con el SDK instalado:

```powershell
dotnet restore YBackup.slnx
dotnet build YBackup/YBackup.csproj -c Debug
```

La solución usa WinUI 3 y necesita las herramientas de empaquetado y generación de recursos de Windows del entorno de Visual Studio. Si MSBuild informa que faltan tareas `Microsoft.Build.AppxPackage` o `Microsoft.Build.Packaging.Pri`, instala o repara el componente de desarrollo de aplicaciones de Windows en Visual Studio.

## Consideraciones

- La contraseña de un ZIP cifrado no se guarda en la configuración; si se pierde, el contenido no se puede descifrar.
- El volcado de base de datos documentado exporta datos de tablas como `INSERT`. No representa una copia física completa con todos los objetos, permisos y propiedades del servidor.
- Las copias diferenciales actuales se aplican a archivos y carpetas; las bases de datos deben respaldarse como copias completas.
- Para usar almacenamiento en la nube, configura una ruta local sincronizada desde la página **Destinos**. El estado de sincronización depende de la aplicación oficial del proveedor.
- La programación se ejecuta mediante el Programador de tareas de Windows con la identidad y permisos configurados para esa tarea.
- Comprueba periódicamente tus copias restaurándolas en una ubicación de prueba.

## Estructura

```text
YBackup.slnx
YBackup/
├── Assets/       Icono y recursos gráficos
├── Models/       Modelos de solicitudes y actividad
├── Services/     Copias, restauración, bases de datos y programación
├── Views/        Vistas WinUI
├── App.xaml      Recursos y temas
└── MainWindow.xaml
```

## Licencia

No se ha definido una licencia de distribución para este proyecto todavía.
****
