using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace RTS.Core
{
    /// <summary>
    /// Yeni Input System (Keyboard.current / Mouse.current) kullanan RTS kamera kontrolcüsü (FAZ 1).
    /// WASD/Ok tuşları ve ekran kenarı kaydırma, tekerlek ile yakınlaştırma ve harita sınırına sabitleme içerir.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CameraController : MonoBehaviour
    {
        public static CameraController Instance { get; private set; }

        [Header("Hareket Ayarları")]
        [SerializeField] private float panSpeed = 18f;
        [SerializeField] private bool enableEdgeScrolling = true;
        [SerializeField] private float edgeBorderThickness = 24f;

        [Header("Yakınlaştırma (Zoom) Ayarları")]
        [SerializeField] private float zoomSpeed = 2.5f;
        [SerializeField] private float minOrthographicSize = 5f;
        [SerializeField] private float maxOrthographicSize = 16f;

        [Header("Harita Sınırları")]
        [SerializeField] private Vector2 minBounds = Vector2.zero;
        [SerializeField] private Vector2 maxBounds = new Vector2(64f, 64f);

        private Camera cam;

        private void Awake()
        {
            Instance = this;
            cam = GetComponent<Camera>();
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }
        }

        private void Start()
        {
            SyncBoundsFromGrid();
            ClampPosition();
        }

        private void SyncBoundsFromGrid()
        {
            if (GridManager.Instance != null)
            {
                minBounds = Vector2.zero;
                maxBounds = new Vector2(GridManager.Instance.MapSize.x, GridManager.Instance.MapSize.y);
            }
        }

        private void LateUpdate()
        {
            if (cam == null) return;

            SyncBoundsFromGrid();
            HandleZoom();
            HandlePan();
            ClampPosition();
        }

        private void HandlePan()
        {
            Vector2 moveDir = Vector2.zero;

            // 1. Klavye (WASD / Ok tuşları) - Yeni Input System
            Keyboard kb = Keyboard.current;
            if (kb != null && !RTS.UI.UIInputGuard.IsTyping) // sohbete yazarken WASD kamerayı kaydırmaz
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) moveDir.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) moveDir.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) moveDir.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) moveDir.x -= 1f;
            }

            // 2. Ekran kenarı kaydırma (oyun penceresi içindeyken).
            // HUD çubukları ekran kenarlarını kapladığı için "fare UI üzerinde değilse" koşulu kenar kaydırmayı
            // üst/alt kenarda tamamen engelliyordu; kenar bandı yalnızca birkaç piksel olduğundan UI kontrolü yapılmaz.
            Mouse mouse = Mouse.current;

            if (enableEdgeScrolling && mouse != null && Application.isFocused)
            {
                Vector2 mousePos = mouse.position.ReadValue();
                if (mousePos.x >= 0f && mousePos.x <= Screen.width &&
                    mousePos.y >= 0f && mousePos.y <= Screen.height)
                {
                    if (mousePos.x <= edgeBorderThickness) moveDir.x -= 1f;
                    else if (mousePos.x >= Screen.width - edgeBorderThickness) moveDir.x += 1f;

                    if (mousePos.y <= edgeBorderThickness) moveDir.y -= 1f;
                    else if (mousePos.y >= Screen.height - edgeBorderThickness) moveDir.y += 1f;
                }
            }

            if (moveDir.sqrMagnitude > 0.001f)
            {
                moveDir.Normalize();
                Vector3 pos = transform.position;
                pos.x += moveDir.x * panSpeed * Time.deltaTime;
                pos.y += moveDir.y * panSpeed * Time.deltaTime;
                transform.position = pos;
            }
        }

        private float GetEffectiveMaxOrthographicSize()
        {
            float mapWidth = Mathf.Max(1f, maxBounds.x - minBounds.x);
            float mapHeight = Mathf.Max(1f, maxBounds.y - minBounds.y);
            float aspect = cam != null && cam.aspect > 0.01f ? cam.aspect : (16f / 9f);

            float maxByHeight = mapHeight * 0.5f;
            float maxByWidth = (mapWidth * 0.5f) / aspect;
            return Mathf.Max(minOrthographicSize, Mathf.Min(maxOrthographicSize, maxByHeight, maxByWidth));
        }

        private void HandleZoom()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            bool pointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (pointerOverUI) return;

            float scrollY = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > 0.01f)
            {
                float step = Mathf.Sign(scrollY) * zoomSpeed;
                cam.orthographicSize = Mathf.Clamp(
                    cam.orthographicSize - step,
                    minOrthographicSize,
                    GetEffectiveMaxOrthographicSize());
            }
        }

        private void ClampPosition()
        {
            cam.orthographicSize = Mathf.Clamp(
                cam.orthographicSize,
                minOrthographicSize,
                GetEffectiveMaxOrthographicSize());

            float halfHeight = cam.orthographicSize;
            float halfWidth = halfHeight * cam.aspect;

            float minX = minBounds.x + halfWidth;
            float maxX = maxBounds.x - halfWidth;
            float minY = minBounds.y + halfHeight;
            float maxY = maxBounds.y - halfHeight;

            Vector3 pos = transform.position;
            pos.x = (minX < maxX) ? Mathf.Clamp(pos.x, minX, maxX) : (minBounds.x + maxBounds.x) * 0.5f;
            pos.y = (minY < maxY) ? Mathf.Clamp(pos.y, minY, maxY) : (minBounds.y + maxBounds.y) * 0.5f;
            pos.z = -10f;
            transform.position = pos;
        }

        /// <summary>
        /// Kamerayı verilen dünya koordinatına (örneğin oyuncunun kendi Town Center'ına) odaklar.
        /// </summary>
        public void FocusOn(Vector2 worldPos)
        {
            if (cam == null) cam = GetComponent<Camera>();
            transform.position = new Vector3(worldPos.x, worldPos.y, -10f);
            ClampPosition();
        }
    }
}

