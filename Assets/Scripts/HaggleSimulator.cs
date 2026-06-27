using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

public class HaggleSimulator : MonoBehaviour
{
    const string ApiUrl = "https://api.groq.com/openai/v1/chat/completions";
    static readonly Regex PriceTagPattern = new Regex(@"\[PRICE:(\d+)\]", RegexOptions.IgnoreCase);
    static readonly Regex OfferTagPattern = new Regex(@"\[OFFER:(\d+)\]", RegexOptions.IgnoreCase);
    static readonly Regex DealTagPattern = new Regex(@"\[DEAL:(\d+)\]", RegexOptions.IgnoreCase);

    enum GameScreen { MainMenu, Haggling, Result }

    [Serializable]
    class MarketplaceListing
    {
        public string sellerName = "Marco";
        public string itemName = "Item";
        public string itemDescription = "Good condition.";
        public int startingPrice = 100;
        public int floorPrice = 70;
    }

    [Serializable]
    class SellListing
    {
        public string itemName = "Item";
        public string itemDescription = "Good condition.";
        public int askingPrice = 100;
        public int floorPrice = 70;
        public string[] buyerNames = { "Alex", "Sam", "Jordan" };
    }

    [SerializeField] string apiKey = "";
    [SerializeField] string model = "llama-3.3-70b-versatile";

    [Header("Buy Listings")]
    [SerializeField] MarketplaceListing[] buyListings;

    [Header("Sell Listings")]
    [SerializeField] SellListing[] sellListings;

    [Header("Chat")]
    [SerializeField] int maxHistoryTurns = 12;

    [Header("Text To Speech")]
    [SerializeField] bool enableTextToSpeech = true;
    [SerializeField] int speechRate = 1;
    [SerializeField] bool speakNpcMessages = true;

    GameScreen screen = GameScreen.MainMenu;
    bool menuShowBuy = true;
    bool isSellMode;

    MarketplaceListing activeBuy;
    SellListing activeSell;
    string activeNpcName;
    int activeBuyerMaxOffer;

    int buyListingIndex;
    int sellListingIndex;
    int totalBuySavings;
    int completedBuyCount;

    string playerInput = "";
    Vector2 scrollPosition;
    Vector2 menuScroll;
    readonly List<ChatBubble> bubbles = new List<ChatBubble>();
    readonly List<ChatMessage> messageHistory = new List<ChatMessage>();

    int startingPrice;
    int floorPrice;
    int currentAskPrice;
    int lowestAskPrice;
    int currentBuyerOffer;
    int highestBuyerOffer;
    int? dealPrice;
    bool isWaitingForResponse;
    bool sessionEnded;
    string statusMessage = "Pick a listing from the marketplace.";
    string lastResultSummary = "";
    string lastGradeText = "";

    GUIStyle sellerBubbleStyle;
    GUIStyle playerBubbleStyle;
    GUIStyle systemBubbleStyle;
    GUIStyle headerStyle;
    GUIStyle scoreStyle;
    GUIStyle phoneBackgroundStyle;
    GUIStyle menuButtonStyle;
    Texture2D sellerBubbleTex;
    Texture2D playerBubbleTex;
    Texture2D systemBubbleTex;
    Texture2D headerTex;
    Texture2D menuHighlightTex;

    NpcSpeech speech;

    struct ChatBubble
    {
        public bool isPlayer;
        public bool isSystem;
        public string text;
    }

    struct ChatMessage
    {
        public string role;
        public string content;

        public ChatMessage(string role, string content)
        {
            this.role = role;
            this.content = content;
        }
    }

    [Serializable]
    class ChatCompletionResponse
    {
        public Choice[] choices;
    }

    [Serializable]
    class Choice
    {
        public ResponseMessage message;
    }

    [Serializable]
    class ResponseMessage
    {
        public string content;
    }

    string ItemName => isSellMode ? activeSell.itemName : activeBuy.itemName;
    int BuySavings => Mathf.Max(0, startingPrice - (dealPrice ?? lowestAskPrice));
    float BuySavingsPercent => startingPrice > 0 ? (BuySavings / (float)startingPrice) * 100f : 0f;
    int SellMargin => dealPrice.HasValue ? Mathf.Max(0, dealPrice.Value - floorPrice) : Mathf.Max(0, highestBuyerOffer - floorPrice);

    void Awake()
    {
        EnsureDefaultListings();
        speech = new NpcSpeech { Enabled = enableTextToSpeech, Rate = speechRate };
        speech.Initialize();
    }

    void OnDestroy()
    {
        speech?.Dispose();
    }

    void EnsureDefaultListings()
    {
        if (buyListings == null || buyListings.Length == 0)
        {
            buyListings = new[]
            {
                new MarketplaceListing
                {
                    sellerName = "Marco",
                    itemName = "Vintage Canon AE-1 Camera",
                    itemDescription = "Film camera in great shape. Includes 50mm lens and strap.",
                    startingPrice = 450,
                    floorPrice = 280
                },
                new MarketplaceListing
                {
                    sellerName = "Jess",
                    itemName = "Ergonomic Gaming Chair",
                    itemDescription = "Used 6 months, no stains, pickup only downtown.",
                    startingPrice = 220,
                    floorPrice = 140
                },
                new MarketplaceListing
                {
                    sellerName = "Derek",
                    itemName = "PS5 Slim + 2 Controllers",
                    itemDescription = "Works perfectly. One controller is slightly scuffed.",
                    startingPrice = 380,
                    floorPrice = 300
                },
                new MarketplaceListing
                {
                    sellerName = "Priya",
                    itemName = "Mountain Bike (Medium)",
                    itemDescription = "Trek hardtail, recently serviced, tires still good.",
                    startingPrice = 350,
                    floorPrice = 240
                }
            };
        }

        if (sellListings == null || sellListings.Length == 0)
        {
            sellListings = new[]
            {
                new SellListing
                {
                    itemName = "MacBook Pro 2019",
                    itemDescription = "13 inch, 256GB, battery health 82%.",
                    askingPrice = 600,
                    floorPrice = 450,
                    buyerNames = new[] { "Alex", "Nina", "Chris" }
                },
                new SellListing
                {
                    itemName = "Fender Strat Copy",
                    itemDescription = "Sunburst, plays well, comes with soft case.",
                    askingPrice = 180,
                    floorPrice = 120,
                    buyerNames = new[] { "Sam", "Leo", "Morgan" }
                },
                new SellListing
                {
                    itemName = "Dyson V8 Vacuum",
                    itemDescription = "All attachments included, filter cleaned last week.",
                    askingPrice = 200,
                    floorPrice = 130,
                    buyerNames = new[] { "Jordan", "Taylor", "Riley" }
                }
            };
        }
    }

    void OnGUI()
    {
        EnsureStyles();

        float phoneWidth = Mathf.Min(420f, Screen.width - 24f);
        float phoneHeight = Mathf.Min(760f, Screen.height - 24f);
        Rect phoneRect = new Rect(
            (Screen.width - phoneWidth) * 0.5f,
            (Screen.height - phoneHeight) * 0.5f,
            phoneWidth,
            phoneHeight);

        GUI.Box(phoneRect, GUIContent.none, phoneBackgroundStyle);

        GUILayout.BeginArea(new Rect(phoneRect.x + 14f, phoneRect.y + 14f, phoneRect.width - 28f, phoneRect.height - 28f));

        if (screen == GameScreen.MainMenu)
            DrawMainMenu();
        else
        {
            DrawPhoneHeader();
            DrawScoreBar();
            DrawMessages();
            DrawStatusLine();

            if (screen == GameScreen.Haggling)
            {
                DrawInputRow();
                DrawActionButtons();
            }

            if (screen == GameScreen.Result)
                DrawResultOverlay(phoneRect);
        }

        GUILayout.EndArea();
    }

    void EnsureStyles()
    {
        if (sellerBubbleStyle != null)
            return;

        sellerBubbleTex = MakeTexture(new Color(0.9f, 0.9f, 0.92f));
        playerBubbleTex = MakeTexture(new Color(0f, 0.48f, 1f));
        systemBubbleTex = MakeTexture(new Color(0.85f, 0.85f, 0.88f));
        headerTex = MakeTexture(new Color(0.94f, 0.94f, 0.96f));
        menuHighlightTex = MakeTexture(new Color(0.88f, 0.93f, 1f));

        sellerBubbleStyle = new GUIStyle(GUI.skin.label)
        {
            wordWrap = true,
            alignment = TextAnchor.UpperLeft,
            padding = new RectOffset(12, 12, 8, 8),
            normal = { textColor = Color.black, background = sellerBubbleTex }
        };

        playerBubbleStyle = new GUIStyle(GUI.skin.label)
        {
            wordWrap = true,
            alignment = TextAnchor.UpperLeft,
            padding = new RectOffset(12, 12, 8, 8),
            normal = { textColor = Color.white, background = playerBubbleTex }
        };

        systemBubbleStyle = new GUIStyle(GUI.skin.label)
        {
            wordWrap = true,
            alignment = TextAnchor.MiddleCenter,
            fontSize = 11,
            padding = new RectOffset(10, 10, 4, 4),
            normal = { textColor = new Color(0.35f, 0.35f, 0.38f), background = systemBubbleTex }
        };

        headerStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            fontSize = 16,
            normal = { textColor = Color.black, background = headerTex }
        };

        scoreStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            wordWrap = true,
            normal = { textColor = new Color(0.15f, 0.15f, 0.18f) }
        };

        phoneBackgroundStyle = new GUIStyle(GUI.skin.box)
        {
            normal = { background = MakeTexture(new Color(0.12f, 0.12f, 0.14f)) }
        };

        menuButtonStyle = new GUIStyle(GUI.skin.box)
        {
            wordWrap = true,
            alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(10, 10, 8, 8),
            normal = { textColor = Color.black, background = MakeTexture(Color.white) }
        };
    }

    void DrawMainMenu()
    {
        GUILayout.BeginVertical(headerStyle);
        GUILayout.Label("Marketplace", GUILayout.Height(28));
        GUILayout.Label("Haggle Simulator", new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 11
        }, GUILayout.Height(18));
        GUILayout.EndVertical();
        GUILayout.Space(8f);

        GUILayout.BeginHorizontal();
        GUI.backgroundColor = menuShowBuy ? new Color(0.75f, 0.88f, 1f) : Color.white;
        if (GUILayout.Button("Buy", GUILayout.Height(32f)))
            menuShowBuy = true;
        GUI.backgroundColor = menuShowBuy ? Color.white : new Color(0.75f, 0.88f, 1f);
        if (GUILayout.Button("Sell", GUILayout.Height(32f)))
            menuShowBuy = false;
        GUI.backgroundColor = Color.white;
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        GUILayout.Label(
            menuShowBuy
                ? $"Total saved this run: ${totalBuySavings}  •  Completed: {completedBuyCount}/{buyListings.Length}"
                : "Buyers will lowball you — hold your price or deal smart.",
            scoreStyle);
        GUILayout.Space(6f);

        float listHeight = Mathf.Min(420f, Screen.height - 280f);
        menuScroll = GUILayout.BeginScrollView(menuScroll, GUILayout.Height(listHeight));

        if (menuShowBuy)
            DrawBuyMenuList();
        else
            DrawSellMenuList();

        GUILayout.EndScrollView();
    }

    void DrawBuyMenuList()
    {
        for (int i = 0; i < buyListings.Length; i++)
        {
            MarketplaceListing listing = buyListings[i];
            string label = $"{listing.itemName}\n{listing.sellerName}  •  ${listing.startingPrice}";
            if (GUILayout.Button(label, menuButtonStyle, GUILayout.Height(52f)))
                StartBuyListing(i);
            GUILayout.Space(4f);
        }
    }

    void DrawSellMenuList()
    {
        for (int i = 0; i < sellListings.Length; i++)
        {
            SellListing listing = sellListings[i];
            int waiting = listing.buyerNames != null ? listing.buyerNames.Length : 1;
            string label = $"{listing.itemName}\nYour ask ${listing.askingPrice}  •  {waiting} buyers interested";
            if (GUILayout.Button(label, menuButtonStyle, GUILayout.Height(52f)))
                StartSellListing(i);
            GUILayout.Space(4f);
        }
    }

    void DrawPhoneHeader()
    {
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("◀ Menu", GUILayout.Width(72f), GUILayout.Height(24f)))
            ReturnToMenu();

        GUILayout.FlexibleSpace();

        string modeLabel = isSellMode ? "Selling" : "Buying";
        GUILayout.Label(modeLabel, new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold
        }, GUILayout.Width(80f), GUILayout.Height(24f));

        GUILayout.FlexibleSpace();
        GUILayout.Label("", GUILayout.Width(72f));
        GUILayout.EndHorizontal();

        GUILayout.BeginVertical(headerStyle);
        GUILayout.Label(activeNpcName, GUILayout.Height(24));
        GUILayout.Label(isSellMode ? "● Buyer messaging you" : "● Seller online", new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 11,
            normal = { textColor = new Color(0.2f, 0.65f, 0.3f) }
        }, GUILayout.Height(18));
        GUILayout.EndVertical();
        GUILayout.Space(8f);
    }

    void DrawScoreBar()
    {
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label(ItemName, new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold });

        if (isSellMode)
        {
            GUILayout.Label(
                $"Your ask ${currentAskPrice}  •  Best offer ${highestBuyerOffer}  •  Min ${floorPrice}",
                scoreStyle);
            if (dealPrice.HasValue)
                GUILayout.Label($"Sold for ${dealPrice.Value} (+${SellMargin} above minimum)", scoreStyle);
        }
        else
        {
            GUILayout.Label(
                $"Listed ${startingPrice}  •  Current ask ${currentAskPrice}  •  Saved ${BuySavings} ({BuySavingsPercent:0}% off)",
                scoreStyle);
            if (dealPrice.HasValue)
                GUILayout.Label($"Deal closed at ${dealPrice.Value}", scoreStyle);
        }

        GUILayout.EndVertical();
        GUILayout.Space(8f);
    }

    void DrawMessages()
    {
        float inputBlock = screen == GameScreen.Result ? 130f : 110f;
        float messageHeight = Mathf.Max(160f, Screen.height - 340f - inputBlock);

        scrollPosition = GUILayout.BeginScrollView(scrollPosition, GUI.skin.box, GUILayout.Height(messageHeight));
        foreach (ChatBubble bubble in bubbles)
        {
            if (bubble.isSystem)
            {
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.Label(bubble.text, systemBubbleStyle, GUILayout.MaxWidth(340f));
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            else if (bubble.isPlayer)
            {
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.Label(bubble.text, playerBubbleStyle, GUILayout.MaxWidth(280f));
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(bubble.text, sellerBubbleStyle, GUILayout.MaxWidth(280f));
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6f);
        }
        GUILayout.EndScrollView();
        GUILayout.Space(6f);
    }

    void DrawStatusLine()
    {
        GUILayout.Label(statusMessage, new GUIStyle(GUI.skin.label) { fontSize = 11 });
    }

    void DrawInputRow()
    {
        if (sessionEnded)
            return;

        GUI.enabled = !isWaitingForResponse;

        GUILayout.BeginHorizontal();
        GUI.SetNextControlName("ChatInput");
        playerInput = GUILayout.TextField(playerInput, GUILayout.Height(34f));

        if (GUILayout.Button(isWaitingForResponse ? "..." : "Send", GUILayout.Width(64f), GUILayout.Height(34f)))
            TrySendMessage();

        GUI.enabled = true;
        GUILayout.EndHorizontal();

        Event e = Event.current;
        if (e.type == EventType.KeyDown &&
            (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
        {
            if (!sessionEnded && !isWaitingForResponse && !string.IsNullOrWhiteSpace(playerInput))
            {
                TrySendMessage();
                e.Use();
                GUI.FocusControl(null);
            }
        }
    }

    void DrawActionButtons()
    {
        if (sessionEnded)
            return;

        GUI.enabled = !isWaitingForResponse;
        GUILayout.BeginHorizontal();

        if (isSellMode)
        {
            if (highestBuyerOffer > 0 && GUILayout.Button($"Accept ${highestBuyerOffer}", GUILayout.Height(30f)))
                AcceptBuyerOffer();
            if (GUILayout.Button("Decline Buyer", GUILayout.Height(30f)))
                EndSession(false);
        }
        else
        {
            if (GUILayout.Button($"Accept ${currentAskPrice}", GUILayout.Height(30f)))
                AcceptCurrentOffer();
            if (GUILayout.Button("Walk Away", GUILayout.Height(30f)))
                EndSession(false);
        }

        GUI.enabled = true;
        GUILayout.EndHorizontal();
    }

    void DrawResultOverlay(Rect phoneRect)
    {
        Rect overlay = new Rect(phoneRect.x + 20f, phoneRect.y + phoneRect.height * 0.24f, phoneRect.width - 40f, 260f);
        GUI.Box(overlay, GUIContent.none);

        GUILayout.BeginArea(overlay);
        GUILayout.Space(10f);

        GUILayout.Label(isSellMode ? "Sale Round Over" : "Haggle Complete", new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 22,
            fontStyle = FontStyle.Bold
        });

        GUILayout.Space(8f);
        GUILayout.Label(lastResultSummary, new GUIStyle(GUI.skin.label)
        {
            wordWrap = true,
            alignment = TextAnchor.MiddleCenter
        });

        GUILayout.Space(6f);
        GUILayout.Label(lastGradeText, new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(0.1f, 0.55f, 0.2f) }
        });

        GUILayout.Space(10f);

        if (!isSellMode)
        {
            if (GUILayout.Button("Haggle Next Random Item", GUILayout.Height(36f)))
                StartRandomBuyListing();
        }
        else if (GUILayout.Button("Next Random Buyer", GUILayout.Height(36f)))
        {
            StartRandomSellListing();
        }

        GUILayout.Space(6f);
        if (GUILayout.Button("Menu", GUILayout.Height(32f)))
            ReturnToMenu();

        GUILayout.EndArea();
    }

    void StartRandomBuyListing()
    {
        if (buyListings == null || buyListings.Length == 0)
            return;

        int index = PickRandomIndex(buyListings.Length, buyListingIndex);
        StartBuyListing(index);
    }

    void StartRandomSellListing()
    {
        if (sellListings == null || sellListings.Length == 0)
            return;

        int index = PickRandomIndex(sellListings.Length, sellListingIndex);
        StartSellListing(index);
    }

    static int PickRandomIndex(int count, int avoidIndex)
    {
        if (count <= 1)
            return 0;

        int index = UnityEngine.Random.Range(0, count);
        if (index == avoidIndex)
            index = (index + 1) % count;

        return index;
    }

    void StartBuyListing(int index)
    {
        isSellMode = false;
        buyListingIndex = index;
        activeBuy = buyListings[index];
        activeNpcName = activeBuy.sellerName;
        startingPrice = activeBuy.startingPrice;
        floorPrice = activeBuy.floorPrice;
        ResetChatState();

        screen = GameScreen.Haggling;
        statusMessage = "Haggle them down. Press Enter to send.";

        string opening =
            $"Hey! The {activeBuy.itemName} is still available. Asking ${startingPrice} — {activeBuy.itemDescription}";
        AddNpcMessage(opening, startingPrice);
    }

    void StartSellListing(int index)
    {
        isSellMode = true;
        sellListingIndex = index;
        activeSell = sellListings[index];
        activeNpcName = PickBuyerName(activeSell);
        startingPrice = activeSell.askingPrice;
        floorPrice = activeSell.floorPrice;
        currentAskPrice = activeSell.askingPrice;
        activeBuyerMaxOffer = Mathf.RoundToInt(activeSell.askingPrice * UnityEngine.Random.Range(0.55f, 0.82f));
        ResetChatState();

        screen = GameScreen.Haggling;
        statusMessage = "Buyers are haggling you — don't go below your minimum.";

        int openingOffer = Mathf.Max(20, activeBuyerMaxOffer - UnityEngine.Random.Range(15, 45));
        string opening =
            $"Hi! Is the {activeSell.itemName} still available? I can do ${openingOffer} cash today if you can meet me nearby.";
        AddNpcMessage(opening, null, openingOffer);
    }

    string PickBuyerName(SellListing listing)
    {
        if (listing.buyerNames == null || listing.buyerNames.Length == 0)
            return "Alex";

        return listing.buyerNames[UnityEngine.Random.Range(0, listing.buyerNames.Length)];
    }

    void ResetChatState()
    {
        bubbles.Clear();
        messageHistory.Clear();
        playerInput = "";
        scrollPosition = Vector2.zero;
        lowestAskPrice = startingPrice;
        currentBuyerOffer = 0;
        highestBuyerOffer = 0;
        dealPrice = null;
        sessionEnded = false;
        isWaitingForResponse = false;

        if (!isSellMode)
        {
            currentAskPrice = startingPrice;
            lowestAskPrice = startingPrice;
        }
    }

    void ReturnToMenu()
    {
        screen = GameScreen.MainMenu;
        statusMessage = "Pick a listing from the marketplace.";
    }

    void TrySendMessage()
    {
        string trimmed = playerInput.Trim();
        if (string.IsNullOrEmpty(trimmed) || isWaitingForResponse || sessionEnded)
            return;

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            statusMessage = "Add your Groq API key in the Inspector.";
            return;
        }

        playerInput = "";
        AddPlayerMessage(trimmed);
        StartCoroutine(SendChatRequest(trimmed));
    }

    void AcceptCurrentOffer()
    {
        if (sessionEnded || isWaitingForResponse || isSellMode)
            return;

        SendForcedMessage($"Deal — I'll take it for ${currentAskPrice}.");
    }

    void AcceptBuyerOffer()
    {
        if (sessionEnded || isWaitingForResponse || !isSellMode || highestBuyerOffer <= 0)
            return;

        SendForcedMessage($"OK, ${highestBuyerOffer} works. Let's meet up.");
    }

    void SendForcedMessage(string text)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            statusMessage = "Add your Groq API key in the Inspector.";
            return;
        }

        AddPlayerMessage(text);
        StartCoroutine(SendChatRequest(text));
    }

    void EndSession(bool fromDeal)
    {
        sessionEnded = true;
        screen = GameScreen.Result;

        if (isSellMode)
        {
            if (fromDeal && dealPrice.HasValue)
            {
                lastResultSummary = $"You sold the {ItemName} for ${dealPrice.Value}. That is ${SellMargin} above your minimum of ${floorPrice}.";
                lastGradeText = GetSellGradeText();
            }
            else
            {
                lastResultSummary = highestBuyerOffer > 0
                    ? $"You declined the buyers. Best offer was ${highestBuyerOffer} (${Mathf.Max(0, highestBuyerOffer - floorPrice)} above your minimum)."
                    : "No deal this time.";
                lastGradeText = "Try again with the next buyer.";
            }

            statusMessage = "Sale chat ended.";
        }
        else
        {
            if (fromDeal && dealPrice.HasValue)
            {
                totalBuySavings += BuySavings;
                completedBuyCount++;
                lastResultSummary = $"You bought it for ${dealPrice.Value} and saved ${BuySavings} ({BuySavingsPercent:0}% off).";
            }
            else
            {
                lastResultSummary = $"Best ask was ${lowestAskPrice}. You could have saved ${BuySavings}.";
            }

            lastGradeText = GetBuyGradeText();
            statusMessage = fromDeal ? "Deal done." : "You walked away.";
        }
    }

    string GetBuyGradeText()
    {
        if (BuySavingsPercent >= 35f) return "Grade: S — Legendary haggler!";
        if (BuySavingsPercent >= 25f) return "Grade: A — Great negotiation!";
        if (BuySavingsPercent >= 15f) return "Grade: B — Solid deal.";
        if (BuySavingsPercent >= 5f) return "Grade: C — Could push harder.";
        return "Grade: D — Paid nearly full price.";
    }

    string GetSellGradeText()
    {
        float marginPct = floorPrice > 0 ? (SellMargin / (float)floorPrice) * 100f : 0f;
        if (marginPct >= 30f) return "Grade: S — Held firm and won!";
        if (marginPct >= 20f) return "Grade: A — Strong seller.";
        if (marginPct >= 10f) return "Grade: B — Decent margin.";
        if (marginPct >= 3f) return "Grade: C — Barely above minimum.";
        return "Grade: D — Sold too cheap.";
    }

    void AddPlayerMessage(string text)
    {
        bubbles.Add(new ChatBubble { isPlayer = true, text = text });
        scrollPosition.y = float.MaxValue;
    }

    void AddNpcMessage(string rawText, int? forcedPrice = null, int? forcedOffer = null)
    {
        string display = StripTags(rawText);
        bubbles.Add(new ChatBubble { isPlayer = false, text = display });
        scrollPosition.y = float.MaxValue;

        if (speakNpcMessages)
            speech.Speak(display);

        ApplyTagsFromResponse(rawText, forcedPrice, forcedOffer);
    }

    void AddSystemMessage(string text)
    {
        bubbles.Add(new ChatBubble { isSystem = true, text = text });
        scrollPosition.y = float.MaxValue;
    }

    IEnumerator SendChatRequest(string userText)
    {
        isWaitingForResponse = true;
        statusMessage = activeNpcName + " is typing...";

        string jsonBody = BuildRequestJson(userText);
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);

        using (UnityWebRequest request = new UnityWebRequest(ApiUrl, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", "Bearer " + apiKey);

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                statusMessage = "Message failed to send.";
                AddSystemMessage("Connection error: " + request.error);
            }
            else
            {
                string reply = ParseReply(request.downloadHandler.text);
                if (string.IsNullOrEmpty(reply))
                {
                    statusMessage = "Could not read reply.";
                    AddSystemMessage("Unexpected response.");
                }
                else
                {
                    messageHistory.Add(new ChatMessage("user", userText));
                    messageHistory.Add(new ChatMessage("assistant", reply));
                    TrimHistory();

                    AddNpcMessage(reply);

                    if (dealPrice.HasValue)
                    {
                        EndSession(true);
                        AddSystemMessage(isSellMode
                            ? $"Sold for ${dealPrice.Value}!"
                            : $"Deal at ${dealPrice.Value}. You saved ${BuySavings}!");
                    }
                    else
                    {
                        statusMessage = isSellMode
                            ? "Hold your ground or accept their best offer."
                            : "Keep pushing — lower is better.";
                    }
                }
            }
        }

        isWaitingForResponse = false;
    }

    void ApplyTagsFromResponse(string rawText, int? forcedPrice, int? forcedOffer)
    {
        Match dealMatch = DealTagPattern.Match(rawText);
        if (dealMatch.Success && int.TryParse(dealMatch.Groups[1].Value, out int deal))
        {
            dealPrice = deal;
            currentAskPrice = deal;
            lowestAskPrice = Mathf.Min(lowestAskPrice, deal);
            currentBuyerOffer = deal;
            highestBuyerOffer = Mathf.Max(highestBuyerOffer, deal);
            return;
        }

        if (isSellMode)
        {
            MatchCollection offerMatches = OfferTagPattern.Matches(rawText);
            if (offerMatches.Count > 0 &&
                int.TryParse(offerMatches[offerMatches.Count - 1].Groups[1].Value, out int offer))
            {
                currentBuyerOffer = offer;
                highestBuyerOffer = Mathf.Max(highestBuyerOffer, offer);
            }
            else if (forcedOffer.HasValue)
            {
                currentBuyerOffer = forcedOffer.Value;
                highestBuyerOffer = Mathf.Max(highestBuyerOffer, forcedOffer.Value);
            }

            MatchCollection priceMatches = PriceTagPattern.Matches(rawText);
            if (priceMatches.Count > 0 &&
                int.TryParse(priceMatches[priceMatches.Count - 1].Groups[1].Value, out int sellerPrice))
                currentAskPrice = sellerPrice;
        }
        else
        {
            MatchCollection priceMatches = PriceTagPattern.Matches(rawText);
            if (priceMatches.Count > 0 &&
                int.TryParse(priceMatches[priceMatches.Count - 1].Groups[1].Value, out int parsed))
            {
                currentAskPrice = parsed;
                lowestAskPrice = Mathf.Min(lowestAskPrice, parsed);
            }
            else if (forcedPrice.HasValue)
            {
                currentAskPrice = forcedPrice.Value;
                lowestAskPrice = Mathf.Min(lowestAskPrice, forcedPrice.Value);
            }
        }
    }

    string BuildSystemPrompt()
    {
        if (isSellMode)
        {
            return
                $"You are {activeNpcName}, a buyer texting on a marketplace app about: {activeSell.itemName}. " +
                $"Details: {activeSell.itemDescription} The seller asks ${activeSell.askingPrice}. " +
                $"You will not pay more than ${activeBuyerMaxOffer} total. " +
                "Write short casual texts. Lowball, push back, and slowly raise your offer if the seller negotiates well. " +
                "Every reply MUST end with [OFFER:###] where ### is your current offer in whole dollars. " +
                "If the seller clearly accepts your offer, confirm and end with [DEAL:###]. " +
                "Never mention tags or game mechanics.";
        }

        return
            $"You are {activeBuy.sellerName}, a seller texting on a marketplace app about: {activeBuy.itemName}. " +
            $"Details: {activeBuy.itemDescription} " +
            $"Your listed price is ${activeBuy.startingPrice}. You must NEVER sell below ${activeBuy.floorPrice}. " +
            "Write short casual texts. Push back on lowballs but drop the price for good arguments. " +
            "Every reply MUST end with [PRICE:###] where ### is your current asking price in whole dollars. " +
            "If the buyer clearly accepts the current price, confirm and end with [DEAL:###]. " +
            "Never mention tags or game mechanics.";
    }

    string BuildRequestJson(string userText)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":\"").Append(EscapeJson(model)).Append("\",\"messages\":[");

        AppendMessage(sb, "system", BuildSystemPrompt());

        int maxMessages = maxHistoryTurns * 2;
        int startIndex = Mathf.Max(0, messageHistory.Count - maxMessages);
        for (int i = startIndex; i < messageHistory.Count; i++)
            AppendMessage(sb, messageHistory[i].role, messageHistory[i].content);

        AppendMessage(sb, "user", userText, trailingComma: false);
        sb.Append("]}");
        return sb.ToString();
    }

    static void AppendMessage(StringBuilder sb, string role, string content, bool trailingComma = true)
    {
        sb.Append("{\"role\":\"").Append(EscapeJson(role))
            .Append("\",\"content\":\"").Append(EscapeJson(content)).Append("\"}");
        if (trailingComma)
            sb.Append(",");
    }

    static string EscapeJson(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        return value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\n", "\\n")
            .Replace("\r", "\\r")
            .Replace("\t", "\\t");
    }

    static string StripTags(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        string stripped = PriceTagPattern.Replace(value, "");
        stripped = OfferTagPattern.Replace(stripped, "");
        stripped = DealTagPattern.Replace(stripped, "");
        return stripped.Trim();
    }

    static string ParseReply(string responseJson)
    {
        try
        {
            ChatCompletionResponse response = JsonUtility.FromJson<ChatCompletionResponse>(responseJson);
            if (response?.choices == null || response.choices.Length == 0)
                return null;

            return response.choices[0].message?.content;
        }
        catch (Exception)
        {
            return null;
        }
    }

    void TrimHistory()
    {
        int maxMessages = maxHistoryTurns * 2;
        while (messageHistory.Count > maxMessages)
            messageHistory.RemoveAt(0);
    }

    static Texture2D MakeTexture(Color color)
    {
        Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        Color[] pixels = { color, color, color, color };
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }
}
