using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[BepInPlugin("ramon.wuhu.desktop", "Wuhu Desktop", "0.9.4")]
public class WuhuDesktopMod : BaseUnityPlugin
{
    private const string MarcaFinComando = "__WUHU_FIN__";

    private bool entrando = true;
    private bool mostrarVentana = false;
    private bool terminalActivo = false;
    private bool comandoEnCurso = false;

    private float tiempoAnterior = 1f;
    private GameObject pantalla3D;
    private Text textoTerminal;

    private Process procesoTerminal;
    private readonly Queue<string> colaTerminal = new Queue<string>();
    private readonly object bloqueoCola = new object();
    private readonly StringBuilder salidaTerminal = new StringBuilder();
    private readonly List<string> comandosAnteriores = new List<string>();

    private string entradaTerminal = "";
    private string directorioTerminal = "";
    private int indiceHistorial = 0;

    private void Awake()
    {
        Logger.LogInfo("Wuhu Desktop cargado");
        SceneManager.sceneLoaded += AlCargarEscena;
    }

    private void Start()
    {
        if (SceneManager.GetActiveScene().buildIndex == 0)
        {
            SceneManager.LoadScene(1);
        }
    }

    private void AlCargarEscena(Scene escena, LoadSceneMode modo)
    {
        Logger.LogInfo(
            "ESCENA CARGADA: " + escena.buildIndex + " - " + escena.name
        );

        if (escena.buildIndex == 1)
        {
            StartCoroutine(EntrarAutomaticamente(escena));
        }
        else if (escena.buildIndex == 2)
        {
            entrando = false;
            Logger.LogInfo("Wuhu Island lista");
            StartCoroutine(CrearPantalla3D());
        }
    }

    private IEnumerator EntrarAutomaticamente(Scene escena)
    {
        Button freeRoam = null;

        while (freeRoam == null)
        {
            freeRoam = BuscarBoton(
                escena,
                "MainMenu/FreeRoamButton/"
            );

            yield return null;
        }

        freeRoam.onClick.Invoke();

        Button mii = null;

        while (mii == null)
        {
            mii = BuscarBoton(
                escena,
                "FreeRoamMenu/MiiButton1/"
            );

            yield return null;
        }

        mii.onClick.Invoke();
    }

    private IEnumerator CrearPantalla3D()
    {
        Camera camara = null;
        Logger.LogInfo("Buscando camara...");

        while (camara == null)
        {
            Camera[] camaras = Resources.FindObjectsOfTypeAll<Camera>();

            for (int i = 0; i < camaras.Length; i++)
            {
                if (
                    camaras[i] != null &&
                    camaras[i].gameObject.scene.isLoaded
                )
                {
                    camara = camaras[i];
                    break;
                }
            }

            if (camara == null)
            {
                yield return null;
            }
        }

        Logger.LogInfo("Camara encontrada: " + camara.name);

        pantalla3D = GameObject.CreatePrimitive(
            PrimitiveType.Quad
        );

        pantalla3D.name = "Pantalla Wuhu Desktop";
        pantalla3D.transform.SetParent(
            camara.transform,
            false
        );
        pantalla3D.transform.localPosition =
            new Vector3(0f, 0f, 4f);
        pantalla3D.transform.localRotation =
            Quaternion.identity;

        pantalla3D.transform.localScale =
            new Vector3(4f, 2.25f, 1f);

        Collider colision =
            pantalla3D.GetComponent<Collider>();

        if (colision != null)
        {
            colision.enabled = false;
        }

        Renderer renderer =
            pantalla3D.GetComponent<Renderer>();

        Shader shader =
            Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
        {
            shader = Shader.Find("UI/Default");
        }

        Material material = new Material(shader);

        material.color = new Color(
            0.005f,
            0.01f,
            0.008f,
            1f
        );

        renderer.material = material;

        CrearTextoTerminal(camara);
        IniciarProcesoTerminal();

        Logger.LogInfo("Pantalla 3D y terminal creadas");
    }

    private void CrearTextoTerminal(Camera camara)
    {
        GameObject objetoCanvas = new GameObject(
            "Canvas Terminal",
            typeof(RectTransform),
            typeof(Canvas)
        );

        RectTransform rectCanvas =
            objetoCanvas.GetComponent<RectTransform>();

        rectCanvas.SetParent(pantalla3D.transform, false);
        rectCanvas.sizeDelta = new Vector2(800f, 450f);
        rectCanvas.localPosition = new Vector3(0f, 0f, -0.01f);
        rectCanvas.localRotation = Quaternion.identity;
        rectCanvas.localScale = new Vector3(
            1f / 800f,
            1f / 450f,
            1f
        );

        Canvas canvas = objetoCanvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = camara;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 100;

        GameObject objetoTexto = new GameObject(
            "Texto Terminal",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Text)
        );

        RectTransform rectTexto =
            objetoTexto.GetComponent<RectTransform>();

        rectTexto.SetParent(rectCanvas, false);
        rectTexto.anchorMin = Vector2.zero;
        rectTexto.anchorMax = Vector2.one;
        rectTexto.offsetMin = new Vector2(24f, 20f);
        rectTexto.offsetMax = new Vector2(-24f, -20f);

        textoTerminal = objetoTexto.GetComponent<Text>();
        textoTerminal.font =
            Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        textoTerminal.fontSize = 25;
        textoTerminal.lineSpacing = 0.9f;
        textoTerminal.alignment = TextAnchor.UpperLeft;
        textoTerminal.horizontalOverflow = HorizontalWrapMode.Wrap;
        textoTerminal.verticalOverflow = VerticalWrapMode.Truncate;
        textoTerminal.supportRichText = false;
        textoTerminal.color = new Color(
            0.15f,
            1f,
            0.38f,
            1f
        );

        salidaTerminal.AppendLine("Wuhu Terminal 0.9");
        salidaTerminal.AppendLine(
            "Pulsa F8 para escribir. ESC para volver al juego."
        );
        salidaTerminal.AppendLine();

        ActualizarTextoTerminal();
    }

    private void IniciarProcesoTerminal()
    {
        DetenerProcesoTerminal();

        directorioTerminal = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile
        );

        if (
            string.IsNullOrEmpty(directorioTerminal) ||
            !Directory.Exists(directorioTerminal)
        )
        {
            directorioTerminal = "/";
        }

        ProcessStartInfo inicio = new ProcessStartInfo();
        inicio.FileName = "/bin/bash";
        inicio.Arguments = "--noprofile --norc";
        inicio.WorkingDirectory = directorioTerminal;
        inicio.UseShellExecute = false;
        inicio.CreateNoWindow = true;
        inicio.RedirectStandardInput = true;
        inicio.RedirectStandardOutput = true;
        inicio.RedirectStandardError = true;

        procesoTerminal = new Process();
        procesoTerminal.StartInfo = inicio;
        procesoTerminal.EnableRaisingEvents = true;
        procesoTerminal.OutputDataReceived += AlRecibirSalida;
        procesoTerminal.ErrorDataReceived += AlRecibirSalida;
        procesoTerminal.Exited += AlCerrarTerminal;

        try
        {
            procesoTerminal.Start();
            procesoTerminal.BeginOutputReadLine();
            procesoTerminal.BeginErrorReadLine();
            procesoTerminal.StandardInput.WriteLine(
                "export TERM=dumb NO_COLOR=1"
            );
            procesoTerminal.StandardInput.Flush();
            Logger.LogInfo("Proceso de terminal iniciado");
        }
        catch (Exception error)
        {
            salidaTerminal.AppendLine(
                "No se pudo iniciar /bin/bash: " + error.Message
            );
            procesoTerminal = null;
            ActualizarTextoTerminal();
            Logger.LogError(error);
        }
    }

    private void AlRecibirSalida(
        object remitente,
        DataReceivedEventArgs evento
    )
    {
        if (evento.Data == null)
        {
            return;
        }

        lock (bloqueoCola)
        {
            colaTerminal.Enqueue(evento.Data);
        }
    }

    private void AlCerrarTerminal(object remitente, EventArgs evento)
    {
        lock (bloqueoCola)
        {
            colaTerminal.Enqueue(
                "__WUHU_PROCESO_CERRADO__"
            );
        }
    }

    private void ProcesarColaTerminal()
    {
        bool huboCambios = false;

        while (true)
        {
            string linea = null;

            lock (bloqueoCola)
            {
                if (colaTerminal.Count > 0)
                {
                    linea = colaTerminal.Dequeue();
                }
            }

            if (linea == null)
            {
                break;
            }

            huboCambios = true;

            if (linea.StartsWith(MarcaFinComando))
            {
                string nuevoDirectorio =
                    linea.Substring(MarcaFinComando.Length);

                if (!string.IsNullOrEmpty(nuevoDirectorio))
                {
                    directorioTerminal = nuevoDirectorio;
                }

                comandoEnCurso = false;
            }
            else if (linea == "__WUHU_PROCESO_CERRADO__")
            {
                comandoEnCurso = false;
                salidaTerminal.AppendLine(
                    "[La terminal se ha cerrado]"
                );
            }
            else
            {
                salidaTerminal.AppendLine(linea);
            }
        }

        if (huboCambios)
        {
            ActualizarTextoTerminal();
        }
    }

    private void EjecutarEntradaTerminal()
    {
        string comando = entradaTerminal;
        entradaTerminal = "";

        salidaTerminal.Append(
            ObtenerPrompt() + comando + "\n"
        );

        if (string.IsNullOrWhiteSpace(comando))
        {
            ActualizarTextoTerminal();
            return;
        }

        comandosAnteriores.Add(comando);
        indiceHistorial = comandosAnteriores.Count;

        if (comando.Trim() == "clear")
        {
            salidaTerminal.Length = 0;
            ActualizarTextoTerminal();
            return;
        }

        if (
            procesoTerminal == null ||
            procesoTerminal.HasExited
        )
        {
            IniciarProcesoTerminal();
        }

        if (procesoTerminal == null)
        {
            ActualizarTextoTerminal();
            return;
        }

        try
        {
            comandoEnCurso = true;
            procesoTerminal.StandardInput.WriteLine(comando);
            procesoTerminal.StandardInput.WriteLine(
                "printf '\\n" +
                MarcaFinComando +
                "%s\\n' \"$PWD\""
            );
            procesoTerminal.StandardInput.Flush();
        }
        catch (Exception error)
        {
            comandoEnCurso = false;
            salidaTerminal.AppendLine(
                "Error al ejecutar: " + error.Message
            );
            Logger.LogError(error);
        }

        ActualizarTextoTerminal();
    }

    private void LeerTecladoTerminal()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            CambiarModoTerminal();
            return;
        }

        if (comandoEnCurso)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.UpArrow))
        {
            if (comandosAnteriores.Count > 0)
            {
                indiceHistorial = Math.Max(
                    0,
                    indiceHistorial - 1
                );
                entradaTerminal =
                    comandosAnteriores[indiceHistorial];
                ActualizarTextoTerminal();
            }

            return;
        }

        if (Input.GetKeyDown(KeyCode.DownArrow))
        {
            if (indiceHistorial < comandosAnteriores.Count - 1)
            {
                indiceHistorial++;
                entradaTerminal =
                    comandosAnteriores[indiceHistorial];
            }
            else
            {
                indiceHistorial = comandosAnteriores.Count;
                entradaTerminal = "";
            }

            ActualizarTextoTerminal();
            return;
        }

        if (
            Input.GetKeyDown(KeyCode.Return) ||
            Input.GetKeyDown(KeyCode.KeypadEnter)
        )
        {
            EjecutarEntradaTerminal();
            return;
        }

        string caracteres = Input.inputString;

        for (int i = 0; i < caracteres.Length; i++)
        {
            char caracter = caracteres[i];

            if (caracter == '\b')
            {
                if (entradaTerminal.Length > 0)
                {
                    entradaTerminal = entradaTerminal.Substring(
                        0,
                        entradaTerminal.Length - 1
                    );
                }
            }
            else if (
                caracter == '\t' ||
                caracter >= ' '
            )
            {
                entradaTerminal += caracter;
            }
        }

        if (caracteres.Length > 0)
        {
            ActualizarTextoTerminal();
        }
    }

    private void CambiarModoTerminal()
    {
        terminalActivo = !terminalActivo;

        if (terminalActivo)
        {
            tiempoAnterior = Time.timeScale;
            Time.timeScale = 0f;
        }
        else
        {
            Time.timeScale = tiempoAnterior;
        }

        Logger.LogInfo(
            "Modo terminal: " +
            (terminalActivo ? "ACTIVO" : "INACTIVO")
        );

        ActualizarTextoTerminal();
    }

    private string ObtenerPrompt()
    {
        string casa = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile
        );
        string ruta = directorioTerminal;

        if (
            !string.IsNullOrEmpty(casa) &&
            ruta.StartsWith(casa)
        )
        {
            ruta = "~" + ruta.Substring(casa.Length);
        }

        return Environment.UserName +
            "@wuhu:" + ruta + "$ ";
    }

    private void ActualizarTextoTerminal()
    {
        if (textoTerminal == null)
        {
            return;
        }

        string contenido = salidaTerminal.ToString();

        if (comandoEnCurso)
        {
            contenido += "[ejecutando...]";
        }
        else
        {
            contenido += ObtenerPrompt();
            contenido += entradaTerminal;

            if (terminalActivo)
            {
                contenido += "█";
            }
        }

        textoTerminal.text = UltimasLineas(contenido, 18);
    }

    private string UltimasLineas(string texto, int cantidad)
    {
        string[] lineas = texto
            .Replace("\r", "")
            .Split('\n');

        int inicio = Math.Max(0, lineas.Length - cantidad);
        StringBuilder resultado = new StringBuilder();

        for (int i = inicio; i < lineas.Length; i++)
        {
            if (i > inicio)
            {
                resultado.Append('\n');
            }

            resultado.Append(lineas[i]);
        }

        return resultado.ToString();
    }

    private Button BuscarBoton(Scene escena, string parteRuta)
    {
        Button[] botones = Resources.FindObjectsOfTypeAll<Button>();

        foreach (Button boton in botones)
        {
            if (
                boton.gameObject.scene == escena &&
                boton.gameObject.activeInHierarchy &&
                ObtenerRuta(boton.transform).Contains(parteRuta)
            )
            {
                return boton;
            }
        }

        return null;
    }

    private string ObtenerRuta(Transform elemento)
    {
        string ruta = elemento.name;
        Transform padre = elemento.parent;

        while (padre != null)
        {
            ruta = padre.name + "/" + ruta;
            padre = padre.parent;
        }

        return ruta;
    }

    private void Update()
    {
        ProcesarColaTerminal();

        if (
            pantalla3D != null &&
            Input.GetKeyDown(KeyCode.F7)
        )
        {
            pantalla3D.SetActive(
                !pantalla3D.activeSelf
            );
        }

        if (
            !entrando &&
            pantalla3D != null &&
            Input.GetKeyDown(KeyCode.F8)
        )
        {
            CambiarModoTerminal();
        }

        if (
            !entrando &&
            Input.GetKeyDown(KeyCode.F10)
        )
        {
            mostrarVentana = !mostrarVentana;
        }

        if (terminalActivo)
        {
            LeerTecladoTerminal();
        }
    }

    private void OnGUI()
    {
        if (entrando)
        {
            GUI.depth = -10000;

            Color colorAnterior = GUI.color;
            GUI.color = Color.black;

            GUI.DrawTexture(
                new Rect(0, 0, Screen.width, Screen.height),
                Texture2D.whiteTexture
            );

            GUI.color = Color.white;

            GUI.Label(
                new Rect(
                    Screen.width / 2 - 100,
                    Screen.height / 2 - 20,
                    250,
                    40
                ),
                "Cargando Wuhu Island..."
            );

            GUI.color = colorAnterior;
            return;
        }

        if (!mostrarVentana)
        {
            return;
        }

        GUI.Box(
            new Rect(30, 30, 460, 175),
            "Wuhu Desktop"
        );

        GUI.Label(
            new Rect(55, 75, 410, 100),
            "F8: entrar o salir de la terminal\n" +
            "F7: mostrar u ocultar pantalla 3D\n" +
            "F10: mostrar u ocultar este menu\n" +
            "ESC: volver al juego"
        );
    }

    private void DetenerProcesoTerminal()
    {
        if (procesoTerminal == null)
        {
            return;
        }

        try
        {
            procesoTerminal.OutputDataReceived -= AlRecibirSalida;
            procesoTerminal.ErrorDataReceived -= AlRecibirSalida;
            procesoTerminal.Exited -= AlCerrarTerminal;

            if (!procesoTerminal.HasExited)
            {
                procesoTerminal.Kill();
            }

            procesoTerminal.Dispose();
        }
        catch
        {
        }

        procesoTerminal = null;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= AlCargarEscena;

        if (terminalActivo)
        {
            Time.timeScale = tiempoAnterior;
        }

        DetenerProcesoTerminal();
    }
}
