using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Runs the whole game: the menu, Story (three levels), Endless (unlocked by
/// finishing Story), the heart health bar, game over and victory. It creates
/// itself when a scene with a "Player"-tagged object loads, so nothing has to be
/// wired up in the scene.
/// </summary>
public class LevelManager : MonoBehaviour
{
    public enum State { Menu, Intro, Playing, LevelClear, GameOver, Victory }
    public enum Mode { Story, Endless }
    enum StartRequest { Menu, Story, Endless }

    [System.Serializable]
    public class LevelSettings
    {
        public string title;
        [Tooltip("Banner image in Resources/Hayu shown when the level starts.")]
        public string banner;
        [Tooltip("One short hint under the banner (leave empty for none).")]
        public string subtitle;
        [Tooltip("Swords that must pass before the level is cleared (ignored on the barrier level).")]
        public int swordCount = 25;
        public float spawnInterval = 0.9f;
        public float swordSpeed = 9f;
        [Range(0f, 1f)] public float diagonalChance;
        public float backgroundSpeed = 0.5f;
        [Tooltip("Texture in Resources/Hayu used for the looping background.")]
        public string background;
        [Tooltip("Layered parallax background: sprites Resources/Hayu/<name>_0, _1, ... ordered far to near. Replaces 'background' when set.")]
        public string parallax;
        [Tooltip("Scroll speed (world units/sec) of each parallax layer, far to near. The sky stays still; the nearest clouds move fastest.")]
        public float[] parallaxSpeeds;
        [Tooltip("Level 3: collect golden swords and throw them at the barrier.")]
        public bool barrierLevel;
    }

    [System.Serializable]
    public class EndlessSky
    {
        [Tooltip("Parallax layers Resources/Hayu/<name>_0, _1, ...")]
        public string parallax;
        public float[] parallaxSpeeds;
        [Tooltip("Cloud wall that rises up the screen when changing to this sky.")]
        public string wipe;
    }

    public static LevelManager Instance { get; private set; }
    static StartRequest pendingStart = StartRequest.Menu;

#if UNITY_EDITOR
    [Tooltip("Editor only: Endless is unlocked without finishing Story, so it can be tested.")]
    public static bool unlockEndlessInEditor = true;
#endif

    const string EndlessUnlockedKey = "HayuEndlessUnlocked";
    const string EndlessBestKey = "HayuEndlessBest";

    public LevelSettings[] levels =
    {
        new LevelSettings { title = "LEVEL 1", banner = "banner_level1", subtitle = "dodge 25 swords", swordCount = 25, spawnInterval = 0.85f, swordSpeed = 9f, diagonalChance = 0f, parallax = "sky1", parallaxSpeeds = new[] { 0f, 0.4f, 1.2f, 3f } },
        new LevelSettings { title = "LEVEL 2", banner = "banner_level2", subtitle = "dodge 25 swords", swordCount = 25, spawnInterval = 0.8f, swordSpeed = 10f, diagonalChance = 0.45f, parallax = "sky2", parallaxSpeeds = new[] { 0f, 0.2f, 0.9f, 2.8f } },
        new LevelSettings { title = "LEVEL 3", banner = "banner_level3", subtitle = "catch gold swords - SPACE to throw", spawnInterval = 1.7f, swordSpeed = 8f, diagonalChance = 0.35f, parallax = "sky3", parallaxSpeeds = new[] { 0f, 0.15f, 0.5f, 1.2f, 2.4f }, barrierLevel = true },
    };

    [Header("Endless")]
    [Tooltip("Skies Endless cycles through, in order.")]
    public EndlessSky[] endlessSkies =
    {
        new EndlessSky { parallax = "endless_day", parallaxSpeeds = new[] { 0f, 0.3f, 1.1f, 2.6f }, wipe = "wipe_day" },
        new EndlessSky { parallax = "endless_dusk", parallaxSpeeds = new[] { 0f, 0.25f, 0.9f, 2.4f }, wipe = "wipe_dusk" },
        new EndlessSky { parallax = "endless_night", parallaxSpeeds = new[] { 0f, 0.03f, 0.8f, 2.2f }, wipe = "wipe_night" },
    };
    [Tooltip("Swords to dodge before the sky changes and the pace picks up.")]
    public int swordsPerSky = 25;
    public float skyChangeSeconds = 2.6f;

    [Header("General")]
    [Tooltip("Mend one crack of the heart after clearing a level (and on each Endless sky change).")]
    public bool healBetweenLevels = true;
    public int barrierHealth = 10;
    public float invulnerableTime = 1.2f;

    public State CurrentState { get; private set; }
    public Mode CurrentMode { get; private set; }
    public int LevelIndex { get; private set; }
    public LevelSettings Level => CurrentMode == Mode.Endless ? endlessLevel : levels[LevelIndex];
    public int Damage { get; private set; }
    public int MaxHits => heartSprites.Length - 1;
    public int Ammo { get; private set; }
    public int SwordsPassed { get; private set; }
    public int TotalDodged { get; private set; }
    public bool Paused { get; private set; }
    public bool CanShoot => CurrentState == State.Playing && !Paused && Level.barrierLevel && barrier != null && !barrier.IsBroken;

    public static bool EndlessUnlocked
    {
        get
        {
#if UNITY_EDITOR
            if (unlockEndlessInEditor) return true;
#endif
            return PlayerPrefs.GetInt(EndlessUnlockedKey, 0) == 1;
        }
    }

    // Scene references
    Player player;
    SpawnObstacles spawner;
    LoopingBackground background;
    ParallaxBackground parallax;
    string parallaxName;
    Vector3 camStartPos;
    Camera cam;
    Vector3 camBaseLocalPos;
    GameManager startScreen;
    bool booted;

    // Endless
    readonly LevelSettings endlessLevel = new LevelSettings { title = "ENDLESS", banner = "banner_endless", swordCount = int.MaxValue };
    int endlessStage;
    int endlessSkyIndex;
    int dodgedThisSky;
    bool changingSky;

    // Art
    Sprite[] heartSprites;
    Sprite goalHeartSprite, gameOverSprite, pickupSprite, titleSprite;
    Sprite clearBanner, winBanner, pausedBanner, retryButton, againButton, storyButton, endlessButton, menuButton;
    Sprite[] barrierSprites;

    // Level 3
    Barrier barrier;
    GoalHeart goalHeart;

    // UI
    TMP_FontAsset font;
    Material textMaterial;
    HealthBar healthBar;
    TextMeshProUGUI progressText, ammoText, bannerSub, overlayMessage, pauseHint, lockHint;
    GameObject ammoGroup, overlay, pauseGroup, menu;
    Image overlayImage, bannerImage, fader;
    CanvasGroup bannerGroup;
    Image overlayButtonImage, overlayMenuButtonImage;
    System.Action overlayAction, overlayMenuAction;
    Image[] menuButtons;
    int menuSelection;
    float lockHintFlash;
    Coroutine shakeRoutine;

    // Same colours as the title art.
    public static Color Pink = new Color32(254, 115, 164, 255);
    public static Color DeepPink = new Color32(206, 0, 73, 255);

    // ------------------------------------------------------------------ bootstrap

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterBootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (var existing in FindObjectsByType<LevelManager>(FindObjectsSortMode.None))
            if (existing.gameObject.scene == scene) return;
        if (GameObject.FindGameObjectWithTag("Player") == null) return;
        new GameObject("Hayu Level Manager").AddComponent<LevelManager>();
    }

    // ------------------------------------------------------------------ lifecycle

    void Awake()
    {
        Instance = this;
        Time.timeScale = 1f;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        LoadArt();

        cam = Camera.main;
        if (cam != null)
        {
            camBaseLocalPos = cam.transform.localPosition;
            camStartPos = cam.transform.position;
        }

        var playerGo = GameObject.FindGameObjectWithTag("Player");
        player = playerGo.GetComponent<Player>();
        if (player == null) player = playerGo.AddComponent<Player>();

        spawner = FindAnyObjectByType<SpawnObstacles>();
        if (spawner == null) spawner = new GameObject("SpawnPoint").AddComponent<SpawnObstacles>();

        background = FindAnyObjectByType<LoopingBackground>();

        // The camera rig used to fly to the right; swords now fly at the player instead.
        foreach (var mover in FindObjectsByType<CameraMovement>(FindObjectsSortMode.None)) mover.enabled = false;

        // The scene's old panels and labels are replaced by this manager's menu and HUD.
        var oldGameOver = FindAnyObjectByType<GameOver>();
        if (oldGameOver != null && oldGameOver.gameOverPanel != null) oldGameOver.gameOverPanel.SetActive(false);
        foreach (var sm in FindObjectsByType<ScoreManager>(FindObjectsSortMode.None))
            if (sm.scoreText != null) sm.scoreText.gameObject.SetActive(false);
        foreach (var hs in FindObjectsByType<HighScore>(FindObjectsSortMode.None))
            if (hs.highScoreText != null) hs.highScoreText.gameObject.SetActive(false);
        if (oldGameOver != null && oldGameOver.highScoreText != null) oldGameOver.highScoreText.gameObject.SetActive(false);

        startScreen = FindAnyObjectByType<GameManager>();
        if (startScreen != null && startScreen.startPanel != null) startScreen.startPanel.SetActive(false);

        BuildUI();
        ApplyLevelBackground(0);
        healthBar.Init(heartSprites);
        CurrentState = State.Menu;
        player.SetControllable(false);
    }

    void Update()
    {
        if (!booted)
        {
            // First frame: every scene Start() has run, so undo the scene GameManager's pause
            // and start whatever was asked for (the menu, or a retry straight into a mode).
            booted = true;
            if (startScreen != null) startScreen.StartGame();
            Time.timeScale = 1f;
            var request = pendingStart;
            pendingStart = StartRequest.Menu;
            if (request == StartRequest.Story) StartStory();
            else if (request == StartRequest.Endless && EndlessUnlocked) StartEndless();
            else ShowMenu();
        }

        bool confirm = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);

        switch (CurrentState)
        {
            case State.Menu:
                UpdateMenu(confirm);
                break;
            case State.GameOver:
            case State.Victory:
                if (!overlay.activeSelf) break;
                if (confirm || Input.GetKeyDown(KeyCode.R)) PressOverlayButton();
                else if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.M)) PressOverlayMenuButton();
                break;
            case State.Intro:
            case State.Playing:
            case State.LevelClear:
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P)) TogglePause();
                else if (Paused && Input.GetKeyDown(KeyCode.M)) Restart(StartRequest.Menu);
                break;
        }

        UpdateHud();
    }

    // ------------------------------------------------------------------ menu

    void ShowMenu()
    {
        CurrentState = State.Menu;
        player.SetControllable(false);
        menuSelection = 0;
        bool unlocked = EndlessUnlocked;
        menuButtons[1].color = unlocked ? Color.white : new Color(1f, 1f, 1f, 0.35f);
        lockHint.gameObject.SetActive(!unlocked);
        menu.SetActive(true);
    }

    void UpdateMenu(bool confirm)
    {
        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) menuSelection = 0;
        if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) menuSelection = 1;
        if (confirm) ChooseMenu(menuSelection);

        // Selected button bobs gently.
        for (int i = 0; i < menuButtons.Length; i++)
        {
            float s = i == menuSelection ? 1.08f + Mathf.Sin(Time.unscaledTime * 5f) * 0.03f : 1f;
            menuButtons[i].transform.localScale = Vector3.one * s;
        }

        lockHintFlash = Mathf.MoveTowards(lockHintFlash, 0f, Time.unscaledDeltaTime * 2f);
        lockHint.color = Color.Lerp(Color.white, Pink, 1f - lockHintFlash);
        lockHint.transform.localScale = Vector3.one * (1f + lockHintFlash * 0.15f);
    }

    void ChooseMenu(int index)
    {
        menuSelection = index;
        if (index == 0)
        {
            menu.SetActive(false);
            StartStory();
        }
        else if (EndlessUnlocked)
        {
            menu.SetActive(false);
            StartEndless();
        }
        else
        {
            lockHintFlash = 1f;
        }
    }

    // ------------------------------------------------------------------ story

    void StartStory()
    {
        CurrentMode = Mode.Story;
        TotalDodged = 0;
        StartCoroutine(BeginLevel(0));
    }

    IEnumerator BeginLevel(int index)
    {
        CurrentState = State.Intro;
        LevelIndex = index;
        SwordsPassed = 0;
        Ammo = 0;

        ApplyLevelBackground(index);
        player.ResetForLevel();
        player.SetControllable(true);

        if (Level.barrierLevel) SpawnBarrier();

        yield return ShowBanner(LoadSprite(Level.banner), Level.subtitle, 2f);

        CurrentState = State.Playing;
        spawner.StartWave(Level);
    }

    IEnumerator LevelCleared()
    {
        CurrentState = State.LevelClear;
        spawner.Stop();

        yield return ShowBanner(clearBanner, "", 1.3f);

        if (healBetweenLevels && Damage > 0)
        {
            Damage--;
            healthBar.SetStage(Damage);
            yield return new WaitForSeconds(0.8f);
        }

        yield return Fade(0f, 1f, 0.4f);
        ClearProjectiles();
        ApplyLevelBackground(LevelIndex + 1);
        player.ResetForLevel();
        yield return Fade(1f, 0f, 0.4f);

        StartCoroutine(BeginLevel(LevelIndex + 1));
    }

    IEnumerator VictoryRoutine()
    {
        CurrentState = State.Victory;
        spawner.Stop();
        player.SetControllable(false);
        if (goalHeart != null) goalHeart.Celebrate();

        bool newlyUnlocked = PlayerPrefs.GetInt(EndlessUnlockedKey, 0) == 0;
        PlayerPrefs.SetInt(EndlessUnlockedKey, 1);
        PlayerPrefs.Save();

        // The heart is whole again.
        while (Damage > 0)
        {
            Damage--;
            healthBar.SetStage(Damage);
            yield return new WaitForSeconds(0.35f);
        }
        yield return new WaitForSeconds(1.2f);

        int best = GameOver.SaveHighScore(TotalDodged);
        string message = TotalDodged + " swords   best " + best;
        if (newlyUnlocked) message += "\nendless unlocked";
        ShowOverlay(winBanner, message, againButton, () => Restart(StartRequest.Story));
    }

    // ------------------------------------------------------------------ endless

    void StartEndless()
    {
        CurrentMode = Mode.Endless;
        TotalDodged = 0;
        StartCoroutine(BeginEndless());
    }

    IEnumerator BeginEndless()
    {
        CurrentState = State.Intro;
        endlessStage = 0;
        endlessSkyIndex = 0;
        dodgedThisSky = 0;
        ConfigureEndless(0);

        var sky = endlessSkies[0];
        SetParallax(sky.parallax, sky.parallaxSpeeds);
        player.ResetForLevel();
        player.SetControllable(true);

        yield return ShowBanner(LoadSprite(endlessLevel.banner), "", 1.6f);

        CurrentState = State.Playing;
        spawner.StartWave(endlessLevel);
    }

    /// <summary>Each sky change makes Endless a little faster and busier.</summary>
    void ConfigureEndless(int stage)
    {
        endlessLevel.spawnInterval = Mathf.Max(0.38f, 0.85f * Mathf.Pow(0.9f, stage));
        endlessLevel.swordSpeed = Mathf.Min(15f, 9f + 0.75f * stage);
        endlessLevel.diagonalChance = Mathf.Min(0.6f, 0.2f * stage);
    }

    IEnumerator ChangeSky()
    {
        changingSky = true;
        dodgedThisSky = 0;
        endlessStage++;
        ConfigureEndless(endlessStage); // the spawner reads these settings live

        if (healBetweenLevels && Damage > 0)
        {
            Damage--;
            healthBar.SetStage(Damage);
        }

        int next = (endlessSkyIndex + 1) % endlessSkies.Length;
        var sky = endlessSkies[next];
        var wipeSprite = LoadSprite(sky.wipe);
        if (wipeSprite != null)
        {
            CloudWipe.Play(wipeSprite, ViewRect, skyChangeSeconds, () =>
            {
                SetParallax(sky.parallax, sky.parallaxSpeeds);
                if (CurrentState == State.GameOver && parallax != null) parallax.speedMultiplier = 0f;
            });
            yield return new WaitForSeconds(skyChangeSeconds);
        }
        else
        {
            SetParallax(sky.parallax, sky.parallaxSpeeds);
        }
        endlessSkyIndex = next;
        changingSky = false;
    }

    // ------------------------------------------------------------------ shared flow

    IEnumerator GameOverRoutine()
    {
        CurrentState = State.GameOver;
        spawner.Stop();
        if (background != null) background.backgroundSpeed = 0f;
        if (parallax != null) parallax.speedMultiplier = 0f;
        player.Die();
        Shake(0.6f, 0.45f);

        yield return new WaitForSeconds(1.8f);

        int best;
        StartRequest retry;
        if (CurrentMode == Mode.Endless)
        {
            best = Mathf.Max(TotalDodged, PlayerPrefs.GetInt(EndlessBestKey, 0));
            PlayerPrefs.SetInt(EndlessBestKey, best);
            PlayerPrefs.Save();
            retry = StartRequest.Endless;
        }
        else
        {
            best = GameOver.SaveHighScore(TotalDodged);
            retry = StartRequest.Story;
        }
        ShowOverlay(gameOverSprite, TotalDodged + " swords   best " + best, retryButton, () => Restart(retry));
    }

    /// <summary>Kept for the scene's old Restart button: retries the current mode.</summary>
    public void Restart(bool sameMode)
    {
        Restart(!sameMode ? StartRequest.Menu : CurrentMode == Mode.Endless ? StartRequest.Endless : StartRequest.Story);
    }

    void Restart(StartRequest request)
    {
        Time.timeScale = 1f;
        pendingStart = request;
        GameManager.gameStarted = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    void TogglePause()
    {
        Paused = !Paused;
        Time.timeScale = Paused ? 0f : 1f;
        pauseGroup.SetActive(Paused);
    }

    // ------------------------------------------------------------------ gameplay events

    /// <summary>Called by a hostile sword when the player touches it. Returns true if it hurt.</summary>
    public bool PlayerHit()
    {
        if (CurrentState != State.Playing && CurrentState != State.Intro) return false;
        if (player.IsInvulnerable) return false;

        Damage = Mathf.Min(Damage + 1, MaxHits);
        healthBar.SetStage(Damage);

        if (Damage >= MaxHits)
        {
            StartCoroutine(GameOverRoutine());
        }
        else
        {
            Shake(0.25f, 0.2f);
            player.StartInvulnerability(invulnerableTime);
        }
        return true;
    }

    /// <summary>Called once for every hostile sword that leaves play (dodged or hit).</summary>
    public void OnSwordResolved(bool dodged)
    {
        if (CurrentState != State.Playing) return;
        if (dodged) TotalDodged++;

        if (CurrentMode == Mode.Endless)
        {
            if (dodged) dodgedThisSky++;
            if (dodgedThisSky >= swordsPerSky && !changingSky) StartCoroutine(ChangeSky());
            return;
        }

        if (Level.barrierLevel) return;
        SwordsPassed++;
        if (SwordsPassed >= Level.swordCount && spawner.Finished)
            StartCoroutine(LevelCleared());
    }

    public void AddAmmo()
    {
        Ammo++;
        healthBar.Pulse(0.08f);
    }

    public bool TryUseAmmo()
    {
        if (!CanShoot || Ammo <= 0) return false;
        Ammo--;
        return true;
    }

    public void OnBarrierBroken(Vector3 position)
    {
        spawner.Stop();
        ClearProjectiles();
        Shake(0.5f, 0.35f);
        Ammo = 0;

        goalHeart = GoalHeart.Create(goalHeartSprite, position, new Vector3(ViewRect.center.x + ViewRect.width * 0.25f, 0f, 0f));
        player.SetFreeMovement(true);
        StartCoroutine(ShowBanner(null, "go to your heart", 1.6f));
    }

    public void OnHeartReached()
    {
        if (CurrentState != State.Playing) return;
        StartCoroutine(VictoryRoutine());
    }

    void SpawnBarrier()
    {
        if (barrier != null) Destroy(barrier.gameObject);
        Rect view = ViewRect;
        barrier = Barrier.Create(barrierSprites, barrierHealth, new Vector3(view.xMax - 1.3f, view.center.y, 0f), view.height);
    }

    void ClearProjectiles()
    {
        foreach (var o in FindObjectsByType<Obstacle>(FindObjectsSortMode.None)) o.Shatter(false);
        foreach (var p in FindObjectsByType<SwordPickup>(FindObjectsSortMode.None)) Destroy(p.gameObject);
        foreach (var t in FindObjectsByType<ThrownSword>(FindObjectsSortMode.None)) Destroy(t.gameObject);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>World-space rectangle the camera currently sees.</summary>
    public static Rect ViewRect
    {
        get
        {
            Camera c = Camera.main;
            if (c == null) return new Rect(-9f, -5f, 18f, 10f);
            float h = c.orthographicSize;
            float w = h * c.aspect;
            Vector3 p = c.transform.position;
            return new Rect(p.x - w, p.y - h, w * 2f, h * 2f);
        }
    }

    public Vector3 PlayerPosition => player != null ? player.transform.position : Vector3.zero;

    public static Sprite LoadSprite(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var s = Resources.Load<Sprite>("Hayu/" + name);
        if (s == null) Debug.LogWarning("Hayu: missing sprite Resources/Hayu/" + name);
        return s;
    }

    void LoadArt()
    {
        heartSprites = new Sprite[5];
        for (int i = 0; i < heartSprites.Length; i++) heartSprites[i] = LoadSprite("heart_" + i);
        goalHeartSprite = LoadSprite("heart_goal");
        gameOverSprite = LoadSprite("gameover");
        titleSprite = LoadSprite("title");
        clearBanner = LoadSprite("banner_clear");
        winBanner = LoadSprite("banner_win");
        pausedBanner = LoadSprite("banner_paused");
        retryButton = LoadSprite("button_retry");
        againButton = LoadSprite("button_again");
        storyButton = LoadSprite("button_story");
        endlessButton = LoadSprite("button_endless");
        menuButton = LoadSprite("button_menu");
        pickupSprite = LoadSprite("sword_pickup");
        barrierSprites = new[] { LoadSprite("barrier_0"), LoadSprite("barrier_1"), LoadSprite("barrier_2") };
    }

    void ApplyLevelBackground(int index)
    {
        if (index >= levels.Length) return;
        var l = levels[index];
        SetParallax(l.parallax, l.parallaxSpeeds);

        if (background == null || !string.IsNullOrEmpty(l.parallax)) return;
        background.backgroundSpeed = l.backgroundSpeed;
        if (!string.IsNullOrEmpty(l.background))
        {
            var tex = Resources.Load<Texture2D>("Hayu/" + l.background);
            if (tex != null) background.SetTexture(tex);
        }
    }

    /// <summary>Show a layered parallax sky (or none, to fall back to the scene's looping quad).</summary>
    void SetParallax(string name, float[] speeds)
    {
        if (parallax != null && parallaxName != name)
        {
            Destroy(parallax.gameObject);
            parallax = null;
        }
        if (!string.IsNullOrEmpty(name) && parallax == null)
        {
            var layers = new List<Sprite>();
            for (int i = 0; ; i++)
            {
                var s = Resources.Load<Sprite>("Hayu/" + name + "_" + i);
                if (s == null) break;
                layers.Add(s);
            }
            if (layers.Count > 0)
            {
                if (speeds == null || speeds.Length == 0) speeds = new[] { 0f, 0.5f, 1.5f };
                parallax = ParallaxBackground.Create(layers.ToArray(), speeds, camStartPos, ViewRect.height);
                parallaxName = name;
            }
        }

        // The scene's single looping quad is hidden while a layered sky is showing.
        if (background != null)
        {
            var quad = background.GetComponent<Renderer>();
            if (quad != null) quad.enabled = parallax == null;
        }
    }

    public void Shake(float duration, float strength)
    {
        if (cam == null) return;
        if (shakeRoutine != null) StopCoroutine(shakeRoutine);
        shakeRoutine = StartCoroutine(ShakeRoutine(duration, strength));
    }

    IEnumerator ShakeRoutine(float duration, float strength)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float s = strength * (1f - t / duration);
            cam.transform.localPosition = camBaseLocalPos + (Vector3)(Random.insideUnitCircle * s);
            yield return null;
        }
        cam.transform.localPosition = camBaseLocalPos;
        shakeRoutine = null;
    }

    // ------------------------------------------------------------------ UI

    void BuildUI()
    {
        CreateFont();

        if (FindAnyObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }

        var canvasGo = new GameObject("Hayu HUD");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();
        var root = canvasGo.transform;

        // Heart health bar (top-left)
        var heartImg = CreateImage(root, "Heart Health", null, new Vector2(0f, 1f), new Vector2(120f, -115f));
        ((RectTransform)heartImg.transform).sizeDelta = new Vector2(190f, 190f);
        healthBar = heartImg.gameObject.AddComponent<HealthBar>();

        // Sword counter (top-centre)
        progressText = CreateText(root, "Progress", 46, new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(600f, 70f));

        // Ammo (top-right, level 3 only)
        ammoGroup = new GameObject("Ammo", typeof(RectTransform));
        ammoGroup.transform.SetParent(root, false);
        var ammoRt = (RectTransform)ammoGroup.transform;
        ammoRt.anchorMin = ammoRt.anchorMax = new Vector2(1f, 1f);
        ammoRt.anchoredPosition = new Vector2(-170f, -100f);
        ammoRt.sizeDelta = new Vector2(300f, 120f);
        var icon = CreateImage(ammoGroup.transform, "Icon", pickupSprite, new Vector2(0.5f, 0.5f), new Vector2(-50f, 0f));
        ((RectTransform)icon.transform).sizeDelta = new Vector2(110f, 110f);
        icon.transform.localRotation = Quaternion.Euler(0f, 0f, -35f);
        ammoText = CreateText(ammoGroup.transform, "Count", 56, new Vector2(0.5f, 0.5f), new Vector2(50f, 0f), new Vector2(120f, 80f));
        ammoText.alignment = TextAlignmentOptions.Left;
        ammoGroup.SetActive(false);

        // Banner (centre): pixel-art title image + one short hint
        var bannerGo = new GameObject("Banner", typeof(RectTransform), typeof(CanvasGroup));
        bannerGo.transform.SetParent(root, false);
        var bannerRt = (RectTransform)bannerGo.transform;
        bannerRt.anchorMin = bannerRt.anchorMax = new Vector2(0.5f, 0.5f);
        bannerRt.sizeDelta = new Vector2(1600f, 300f);
        bannerRt.anchoredPosition = new Vector2(0f, 110f);
        bannerGroup = bannerGo.GetComponent<CanvasGroup>();
        bannerGroup.alpha = 0f;
        bannerGroup.blocksRaycasts = false;
        bannerImage = CreateImage(bannerGo.transform, "Title", null, new Vector2(0.5f, 0.5f), new Vector2(0f, 30f));
        bannerSub = CreateText(bannerGo.transform, "Hint", 40, new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(1600f, 60f));

        // Pause
        pauseGroup = new GameObject("Paused", typeof(RectTransform));
        pauseGroup.transform.SetParent(root, false);
        var pauseImage = CreateImage(pauseGroup.transform, "Title", pausedBanner, new Vector2(0.5f, 0.5f), Vector2.zero);
        SetPixelSize(pauseImage, pausedBanner);
        pauseHint = CreateText(pauseGroup.transform, "Hint", 34, new Vector2(0.5f, 0.5f), new Vector2(0f, -90f), new Vector2(1000f, 50f));
        pauseHint.text = "M for menu";
        pauseGroup.SetActive(false);

        // Menu
        menu = new GameObject("Menu", typeof(RectTransform), typeof(Image));
        menu.transform.SetParent(root, false);
        Stretch((RectTransform)menu.transform);
        var menuBg = menu.GetComponent<Image>();
        menuBg.color = new Color(0.08f, 0.02f, 0.05f, 0.25f);
        menuBg.raycastTarget = false;
        var title = CreateImage(menu.transform, "Title", titleSprite, new Vector2(0.5f, 0.5f), new Vector2(0f, 190f));
        SetPixelSize(title, titleSprite, 20f);
        menuButtons = new[]
        {
            CreateButton(menu.transform, "Story", storyButton, new Vector2(0f, -110f), 9f, () => ChooseMenu(0)),
            CreateButton(menu.transform, "Endless", endlessButton, new Vector2(0f, -230f), 9f, () => ChooseMenu(1)),
        };
        lockHint = CreateText(menu.transform, "Locked", 32, new Vector2(0.5f, 0.5f), new Vector2(0f, -305f), new Vector2(1000f, 50f));
        lockHint.text = "finish story to unlock";
        menu.SetActive(false);

        // Overlay (game over / victory)
        overlay = new GameObject("Overlay", typeof(RectTransform), typeof(Image));
        overlay.transform.SetParent(root, false);
        Stretch((RectTransform)overlay.transform);
        overlay.GetComponent<Image>().color = new Color(0.08f, 0.02f, 0.05f, 0.6f);
        overlayImage = CreateImage(overlay.transform, "Picture", null, new Vector2(0.5f, 0.5f), new Vector2(0f, 150f));
        overlayMessage = CreateText(overlay.transform, "Message", 40, new Vector2(0.5f, 0.5f), new Vector2(0f, -65f), new Vector2(1500f, 120f));
        overlayButtonImage = CreateButton(overlay.transform, "Button", null, new Vector2(0f, -190f), 7f, PressOverlayButton);
        overlayMenuButtonImage = CreateButton(overlay.transform, "Menu", menuButton, new Vector2(0f, -290f), 5f, PressOverlayMenuButton);
        overlay.SetActive(false);

        // Full-screen fader for level transitions
        fader = CreateImage(root, "Fader", null, Vector2.zero, Vector2.zero);
        Stretch((RectTransform)fader.transform);
        fader.color = new Color(0f, 0f, 0f, 0f);
    }

    void CreateFont()
    {
        var ttf = Resources.Load<Font>("Hayu/pixel_font");
        if (ttf != null) font = TMP_FontAsset.CreateFontAsset(ttf);
        if (font == null) font = TMP_Settings.defaultFontAsset;
        if (font == null) return;

        // Minecraft-style hard drop shadow in the title's dark pink.
        textMaterial = new Material(font.material);
        textMaterial.EnableKeyword(ShaderUtilities.Keyword_Underlay);
        textMaterial.SetColor(ShaderUtilities.ID_UnderlayColor, DeepPink);
        textMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.9f);
        textMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.9f);
        textMaterial.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0f);
        textMaterial.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0f);
    }

    void UpdateHud()
    {
        if (progressText == null) return;
        bool inGame = CurrentState != State.Menu;
        healthBar.gameObject.SetActive(inGame);

        string progress = "";
        if (inGame && CurrentState != State.GameOver)
        {
            if (CurrentMode == Mode.Endless) progress = TotalDodged.ToString();
            else if (!Level.barrierLevel) progress = Mathf.Min(SwordsPassed, Level.swordCount) + " / " + Level.swordCount;
        }
        progressText.text = progress;

        bool showAmmo = inGame && Level.barrierLevel && barrier != null && !barrier.IsBroken && CurrentState == State.Playing;
        if (ammoGroup.activeSelf != showAmmo) ammoGroup.SetActive(showAmmo);
        ammoText.text = Ammo.ToString();
    }

    void ShowOverlay(Sprite picture, string message, Sprite button, System.Action action)
    {
        overlayImage.sprite = picture;
        overlayImage.enabled = picture != null;
        if (picture != null)
        {
            // Small sprites are pixel-art banners; big ones (like GAME OVER) are full images.
            if (picture.rect.width < 300f) SetPixelSize(overlayImage, picture);
            else ((RectTransform)overlayImage.transform).sizeDelta = picture.rect.size * (380f / picture.rect.height);
        }
        overlayMessage.text = message;
        overlayButtonImage.sprite = button;
        SetPixelSize(overlayButtonImage, button, 7f);
        overlayAction = action;
        overlayMenuAction = () => Restart(StartRequest.Menu);
        overlay.SetActive(true);
    }

    void PressOverlayButton()
    {
        var a = overlayAction;
        overlayAction = null;
        a?.Invoke();
    }

    void PressOverlayMenuButton()
    {
        var a = overlayMenuAction;
        overlayMenuAction = null;
        a?.Invoke();
    }

    IEnumerator ShowBanner(Sprite title, string hint, float hold)
    {
        bannerImage.sprite = title;
        bannerImage.enabled = title != null;
        if (title != null) SetPixelSize(bannerImage, title);
        bannerSub.text = hint ?? "";

        var rt = (RectTransform)bannerGroup.transform;
        for (float t = 0f; t < 0.25f; t += Time.deltaTime)
        {
            float k = t / 0.25f;
            bannerGroup.alpha = k;
            rt.localScale = Vector3.one * Mathf.Lerp(1.15f, 1f, k);
            yield return null;
        }
        bannerGroup.alpha = 1f;
        rt.localScale = Vector3.one;
        yield return new WaitForSeconds(hold);
        for (float t = 0f; t < 0.25f; t += Time.deltaTime)
        {
            bannerGroup.alpha = 1f - t / 0.25f;
            yield return null;
        }
        bannerGroup.alpha = 0f;
    }

    IEnumerator Fade(float from, float to, float duration)
    {
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            fader.color = new Color(0f, 0f, 0f, Mathf.Lerp(from, to, t / duration));
            yield return null;
        }
        fader.color = new Color(0f, 0f, 0f, to);
    }

    TextMeshProUGUI CreateText(Transform parent, string name, float size, Vector2 anchor, Vector2 pos, Vector2 box)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = box;
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        if (textMaterial != null) t.fontSharedMaterial = textMaterial;
        t.fontSize = size;
        t.alignment = TextAlignmentOptions.Center;
        t.color = Pink;
        t.raycastTarget = false;
        t.overflowMode = TextOverflowModes.Overflow;
        return t;
    }

    static Image CreateImage(Transform parent, string name, Sprite sprite, Vector2 anchor, Vector2 pos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.preserveAspect = true;
        img.raycastTarget = false;
        return img;
    }

    /// <summary>A clickable pixel-art image (works with mouse and touch).</summary>
    static Image CreateButton(Transform parent, string name, Sprite sprite, Vector2 pos, float pixelScale, UnityEngine.Events.UnityAction onClick)
    {
        var img = CreateImage(parent, name, sprite, new Vector2(0.5f, 0.5f), pos);
        SetPixelSize(img, sprite, pixelScale);
        img.raycastTarget = true;
        var button = img.gameObject.AddComponent<Button>();
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.85f, 0.9f);
        colors.pressedColor = new Color(0.8f, 0.7f, 0.75f);
        colors.selectedColor = Color.white;
        button.colors = colors;
        button.onClick.AddListener(onClick);
        return img;
    }

    /// <summary>Size a pixel-art sprite as a whole multiple of its pixels so it stays crisp.</summary>
    static void SetPixelSize(Image img, Sprite sprite, float scale = 11f)
    {
        if (sprite == null) return;
        ((RectTransform)img.transform).sizeDelta = sprite.rect.size * scale;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}
