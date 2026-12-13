using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using System.Collections;
using UnityEngine.Video;

public class DisplayedPanelManager : MonoBehaviour
{
    [SerializeField] ARTrackedImageManager manager;
    [SerializeField] GameObject infoPanel;
    [SerializeField] TMPro.TextMeshProUGUI titleText;
    [SerializeField] TMPro.TextMeshProUGUI bodyText;
    [SerializeField] AudioSource narration;
    [SerializeField] UnityEngine.UI.Image artworkImage;   // picture shown on the panel
    [SerializeField] GameObject playButton;     // audio play icon
    [SerializeField] GameObject pauseButton;    // audio pause icon
    [SerializeField] GameObject loadingPanel;   // loading-dots overlay shown before the panel
    [SerializeField] float loadingSeconds = 1f;

    [Header("Video controls (for video paintings)")]
    [SerializeField] GameObject videoControls;   // play/pause UI shown only while a video plays
    [SerializeField] GameObject videoPlayButton;
    [SerializeField] GameObject videoPauseButton;

    // one entry per painting
    [System.Serializable]
    public class Artwork
    {
        public string imageName;   // must match Reference Image name
        public string[] aliases;   // extra Reference Image names (e.g. a QR code) that show this same painting
        public string title;
        [TextArea] public string description;
        public AudioClip audio;
        public Sprite image;       // picture shown on the panel
        public GameObject videoPrefab;   // optional: if set, this prefab is shown ON the painting (no panel)
    }
    [SerializeField] Artwork[] artworks;

    string currentName;
    GameObject currentVideoInstance;   // the prefab spawned for the current video painting
    VideoPlayer currentVideo;          // the VideoPlayer inside that prefab

    void OnEnable()  => manager.trackablesChanged.AddListener(OnChanged);
    void OnDisable() => manager.trackablesChanged.RemoveListener(OnChanged);

    void Start()
    {
        if (loadingPanel != null) loadingPanel.SetActive(false);
        if (infoPanel != null) infoPanel.SetActive(false);
        if (videoControls != null) videoControls.SetActive(false);
    }

    void OnChanged(ARTrackablesChangedEventArgs<ARTrackedImage> e)
    {
        foreach (var img in e.added)   HandleImage(img);
        foreach (var img in e.updated) HandleImage(img);
    }

    // true if the detected reference image name matches this artwork's imageName OR any of its aliases
    static bool NameMatches(Artwork a, string name)
    {
        name = name.Trim();
        if (!string.IsNullOrEmpty(a.imageName) &&
            string.Equals(a.imageName.Trim(), name, System.StringComparison.OrdinalIgnoreCase))
            return true;

        if (a.aliases != null)
            foreach (var alias in a.aliases)
                if (!string.IsNullOrEmpty(alias) &&
                    string.Equals(alias.Trim(), name, System.StringComparison.OrdinalIgnoreCase))
                    return true;

        return false;
    }

    void HandleImage(ARTrackedImage img)
    {
        if (img.trackingState != TrackingState.Tracking) return;

        string name = img.referenceImage.name;
        if (name == currentName) return;   // already showing this one

        var art = System.Array.Find(artworks, a => NameMatches(a, name));
        if (art == null)
        {
            Debug.LogWarning($"No artwork entry matches reference image '{name}'");
            return;
        }

        currentName = name;
        StopAllCoroutines();

        // remove the prefab spawned for the previous painting (unsubscribe safely)
        if (currentVideoInstance != null)
        {
            var vpOld = currentVideoInstance.GetComponentInChildren<VideoPlayer>();
            if (vpOld != null)
            {
                vpOld.loopPointReached -= OnVideoEnded;
                vpOld.errorReceived -= OnVideoError;
            }
            Destroy(currentVideoInstance);
        }
        currentVideo = null;
        if (videoControls != null) videoControls.SetActive(false);

        if (art.videoPrefab != null)
        {
            // this painting has a video prefab -> spawn it pinned on the artwork, no panel
            if (infoPanel != null) infoPanel.SetActive(false);
            currentVideoInstance = Instantiate(art.videoPrefab, img.transform, false);
            currentVideoInstance.transform.localPosition = Vector3.zero;
            // make the video exactly the size of the tracked painting
            currentVideoInstance.transform.localScale = new Vector3(img.size.x, img.size.y, 1f);

            currentVideo = currentVideoInstance.GetComponentInChildren<VideoPlayer>();
            if (currentVideo != null)
            {
                Debug.Log($"DisplayedPanelManager: spawned video prefab '{currentVideoInstance.name}' and found VideoPlayer.");
                currentVideo.loopPointReached += OnVideoEnded;
                currentVideo.errorReceived += OnVideoError;
                currentVideo.Play();
            }
            else
            {
                Debug.LogWarning($"DisplayedPanelManager: spawned video prefab '{currentVideoInstance.name}' but no VideoPlayer found.");
            }
            if (videoControls != null) videoControls.SetActive(true);
            RefreshVideoButton();
        }
        else
        {
            // normal painting -> details panel
            StartCoroutine(ShowAfterLoading(art));
        }
    }

    // true while a video is spawned and playing
    public bool IsVideoPlaying => currentVideo != null && currentVideo.isPlaying;
    // true while any video is on screen (playing or paused)
    public bool HasVideo => currentVideo != null;

    // hook this to the video Play/Pause button
    public void ToggleVideo()
    {
        if (currentVideo == null) return;
        if (currentVideo.isPlaying) currentVideo.Pause();
        else                        currentVideo.Play();
        RefreshVideoButton();
    }

    void RefreshVideoButton()
    {
        bool playing = currentVideo != null && currentVideo.isPlaying;
        if (videoPlayButton  != null) videoPlayButton.SetActive(!playing);
        if (videoPauseButton != null) videoPauseButton.SetActive(playing);
    }

    void OnVideoEnded(VideoPlayer vp)
    {
        Debug.Log("DisplayedPanelManager: video ended.");
        RefreshVideoButton();
    }

    void OnVideoError(VideoPlayer vp, string message)
    {
        Debug.LogError($"DisplayedPanelManager: VideoPlayer error - {message}");
    }

    IEnumerator ShowAfterLoading(Artwork art)
    {
        infoPanel.SetActive(false);
        if (loadingPanel != null) loadingPanel.SetActive(true);

        yield return new WaitForSecondsRealtime(loadingSeconds);

        if (loadingPanel != null) loadingPanel.SetActive(false);

        titleText.text = art.title;
        // trailing blank lines add breathing room below the last line so the
        // paragraph end isn't jammed against the bottom of the scroll view
        bodyText.text  = art.description + "\n\n\n";
        narration.clip = art.audio;
        if (artworkImage != null && art.image != null) artworkImage.sprite = art.image;
        infoPanel.SetActive(true);

        narration.Stop();   // wait for the play button
        RefreshPlayPauseButton();

        // reset the description scroll view to the top (it otherwise opens wherever
        // it was left / mid-way after the Content Size Fitter resizes the text)
        var scroll = infoPanel.GetComponentInChildren<UnityEngine.UI.ScrollRect>(true);
        if (scroll != null)
        {
            yield return null;              // let the layout/Content Size Fitter settle
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 1f;   // 1 = top
        }
    }

    // hook to the Play/Pause button
    public void ToggleAudio()
    {
        if (narration.isPlaying) narration.Pause();
        else                     narration.Play();

        // NOTE: do NOT swap the play/pause icons here. RefreshPlayPauseButton()
        // (called every frame from Update) toggles SetActive on the two overlapping
        // buttons. Doing it while the click is still being dispatched would deactivate
        // the button the finger is pressing mid-click, which makes the EventSystem
        // drop or double-fire the click on Android (the "audio button is inconsistent"
        // symptom). Deferring the swap to the next Update lets pointer-up finish on
        // the same button that registered the press.
    }

    // hook to the Close button
    public void ClosePanel()
    {
        narration.Stop();
        infoPanel.SetActive(false);
        currentName = null;   // allow the same painting to be recognised again
        RefreshPlayPauseButton();
    }

    void Update()
    {
        RefreshPlayPauseButton();
        RefreshVideoButton();
    }

    void RefreshPlayPauseButton()
    {
        bool hasClip = narration != null && narration.clip != null;
        bool playing = hasClip && narration.isPlaying;
        // hide both buttons when the painting has no narration clip, otherwise the
        // play button is a dead tap (e.g. the deleted Tari Tayub audio)
        if (playButton  != null) playButton.SetActive(hasClip && !playing);
        if (pauseButton != null) pauseButton.SetActive(playing);
    }
}
