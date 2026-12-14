using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using Barotrauma.Networking;
using HarmonyLib;

namespace TSM.Quartermaster
{
    public sealed class TSMTerminal : ItemComponent
    {
        public TSMTerminal(Item item, ContentXElement element) : base(item, element) { }

        public override bool Select(Character user)
        {
#if CLIENT
            if (user == Character.Controlled) { Requisition.Open(item); }
#endif
            // The terminal does not take over the character's selected machine slot.
            return false;
        }
    }

    public sealed partial class Requisition : IAssemblyPlugin
    {
        private const string RequestId = "tsmqm.store.req.4";
        private const string ResponseId = "tsmqm.store.view.4";
        private static readonly Identifier VipFlag = new Identifier("tsm_vip_save_1");
        private static readonly Identifier VipEvent = new Identifier("tsmqm_vip_grant");
        private static readonly Dictionary<Identifier, int> RoundCounts = new();
        private static readonly Dictionary<Identifier, Offer[]> Catalogs = new();
        private static readonly HashSet<Identifier> LoggedConfigs = new();
        private static bool vipPending;
        private Harmony harmony;
        private bool ready;
#if SERVER
        private static readonly ConditionalWeakTable<Client, Session> Sessions = new();
        private sealed class Session
        {
            public double NextRequest;
            public ushort Terminal;
            public uint Serial;
        }
#endif

        private sealed record Offer(Identifier Id, Identifier Stock, Identifier Catalog, string Category,
            string Subcategory, string Product, string Zh, string En, string SubZh, string SubEn, string Payment,
            Identifier Faction, float MinReputation, float ReputationCost, Identifier Token, int TokenCost,
            int RoundLimit, int CampaignLimit, ItemPrefab[] Goods, ContentXElement[] Requirements, bool Vip);

        private enum Result : byte
        {
            Ready, Purchased, Retry, NoTerminal, OutOfStock, Reputation, Tokens, Locked, Unavailable
        }
        private sealed record Availability(int Round, int Campaign, Result Status);

        public void Initialize()
        {
        }
        public void PreInitPatching()
        {
            harmony = new Harmony("tsm.requisition.store");
            harmony.Patch(AccessTools.Method(typeof(ItemComponent), "Load",
                new[] { typeof(ContentXElement), typeof(Item), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(Requisition), nameof(LoadComponent)));
            harmony.Patch(AccessTools.Method(typeof(EventManager), "StartRound", new[] { typeof(Level) }),
                postfix: new HarmonyMethod(typeof(Requisition), nameof(NewRound)));
            ready = true;
        }

        public void OnLoadCompleted()
        {
            if (!ready)
            {
                return;
            }
            var network = LuaCsSetup.Instance.NetworkingService;
#if SERVER
            network.Receive(RequestId, ReceiveRequest);
#else
            network.Receive(ResponseId, ReceiveView);
            InstallGui(harmony);
#endif
            LuaCsLogger.Log("[TSM 终端] 军需商店 0.4.0 已加载。");
        }

        public void Dispose()
        {
#if CLIENT
            Close();
#endif
            NewRound();
            harmony?.UnpatchSelf();
        }

        private static bool LoadComponent(ContentXElement __0, Item __1, ref ItemComponent __result)
        {
            switch (__0.Name.LocalName.ToLowerInvariant())
            {
                case "tsmterminal":
                    __result = new TSMTerminal(__1, __0);
                    return false;
                case "tsmterminaloffer":
                    __result = null;
                    return false;
                default:
                    return true;
            }
        }

        private static void NewRound()
        {
            RoundCounts.Clear();
            Catalogs.Clear();
            vipPending = false;
#if SERVER
            Sessions.Clear();
#else
            Close();
#endif
        }

        private static bool CanUse(Item terminal, Character user)
        {
            return GameMain.GameSession?.GameMode is CampaignMode && terminal != null && user != null &&
                !terminal.Removed && terminal.Submarine?.Info?.IsOutpost == true &&
                terminal.GetComponent<TSMTerminal>() != null &&
                !user.Removed && !user.IsDead && !user.IsIncapacitated &&
                user.CanInteractWith(terminal, checkLinked: false);
        }

        // Catalog data lives inside the terminal, outside the item's component list.
        // Continue reading legacy offers from other content packs.
        private static IEnumerable<ContentXElement> OfferElements(ItemPrefab prefab)
        {
            foreach (var node in prefab.ConfigElement.Elements())
            {
                if (node.NameAsIdentifier() == "tsmterminaloffer") { yield return node; }
                if (node.NameAsIdentifier() != "tsmterminal") { continue; }
                foreach (var catalog in node.Elements())
                {
                    if (catalog.NameAsIdentifier() != "tsmoffers") { continue; }
                    foreach (var offer in catalog.Elements())
                    {
                        if (offer.NameAsIdentifier() == "tsmterminaloffer") { yield return offer; }
                    }
                }
            }
        }

        private static Offer[] GetCatalog(Item terminal)
        {
            ContentXElement component = terminal.Prefab.ConfigElement.Elements()
                .First(e => e.NameAsIdentifier() == "tsmterminal");
            Identifier catalog = component.GetAttributeIdentifier("catalog", "tsm");
            if (Catalogs.TryGetValue(catalog, out var cached))
            {
                return cached;
            }

            var entries = new List<Offer>();
            var badges = new HashSet<Identifier>();
            foreach (ItemPrefab itemPrefab in ItemPrefab.Prefabs)
                foreach (var xml in OfferElements(itemPrefab))
                {
                    if (xml.GetAttributeIdentifier("catalog", "tsm") != catalog)
                    {
                        continue;
                    }
                    Identifier id = xml.GetAttributeIdentifier("id", itemPrefab.Identifier);
                    string payment = xml.GetAttributeString("payment", "reputation").ToLowerInvariant();
                    bool vip = payment == "vip" && id == VipEvent;
                    var goods = vip ? Array.Empty<ItemPrefab>() : xml.GetAttributeIdentifierArray("rewards",
                            new[] { itemPrefab.Identifier }).Select(identifier =>
                                ItemPrefab.Prefabs.TryGet(identifier, out var goodsPrefab) ? goodsPrefab : null).ToArray();
                    string category = xml.GetAttributeString("category", "supplies").ToLowerInvariant();
                    int tokenCost = xml.GetAttributeInt("tokencost", 0);
                    int round = xml.GetAttributeInt("roundlimit", 0), total = xml.GetAttributeInt("campaignlimit", 0);
                    float min = xml.GetAttributeFloat("minreputation", 0), price = xml.GetAttributeFloat("reputationcost", 0);
                    var requirements = xml.Elements().Where(e => e.NameAsIdentifier() == "require").ToArray();
                    if (id.IsEmpty || (!vip && (goods.Length is < 1 or > 32 || goods.Any(g => g == null ||
                            g.ConfigElement.Elements().Any(e => e.NameAsIdentifier() == "tsmterminal")))) ||
                        !(payment == "reputation" || (payment == "tokens" && tokenCost is > 0 and <= 100) || vip) ||
                        !(category == "equipment" || category == "supplies" || category == "services") ||
                        round < 0 || total < 0 || !float.IsFinite(min) || !float.IsFinite(price) || price < 0 ||
                        requirements.Any(e => e.GetAttributeIdentifier("key", Identifier.Empty).IsEmpty))
                    {
                        LogConfig(id, "项目参数或商品标识无效，已跳过");
                        continue;
                    }
                    var stock = xml.GetAttributeIdentifier("stockkey", id);
                    if (entries.Any(o => o.Stock == stock && (o.RoundLimit != round || o.CampaignLimit != total)))
                    {
                        LogConfig(id, "共用库存的两种限额必须相同，已跳过");
                        continue;
                    }
                    if (!badges.Add(id))
                    {
                        LogConfig(id, "项目 id 重复，已跳过重复项");
                        continue;
                    }
                    string sub = xml.GetAttributeString("subcategory", "general");
                    entries.Add(new Offer(id, stock, catalog, category, sub, xml.GetAttributeString("product", id.Value),
                        xml.GetAttributeString("name", ""), xml.GetAttributeString("nameen", ""),
                        xml.GetAttributeString("subcategoryname", sub == "general" ? "常规" : sub),
                        xml.GetAttributeString("subcategorynameen", sub == "general" ? "General" : sub), payment,
                        xml.GetAttributeIdentifier("faction", "tsm"), min, price,
                        xml.GetAttributeIdentifier("token", "tsm_identifier"), tokenCost, round, total, goods, requirements, vip));
                }
            var selected = entries.OrderBy(o => o.Category, StringComparer.Ordinal).ThenBy(o => o.Subcategory, StringComparer.Ordinal)
                .ThenBy(o => o.Product, StringComparer.Ordinal).ThenBy(o => o.Id.Value, StringComparer.Ordinal).Take(512).ToArray();
            Catalogs.Add(catalog, selected);
            return selected;
        }

        private static void LogConfig(Identifier id, string message)
        {
            if (LoggedConfigs.Add(id))
            {
                LuaCsLogger.Log("[TSM 终端] " + id + " " + message);
            }
        }

        private static Identifier SaveKey(Offer offer) => new Identifier("tsmqm_count_" + offer.Stock.Value);
        private static int CampaignCount(CampaignMode campaign, Offer offer) => campaign.CampaignMetadata.GetValue(SaveKey(offer)) switch
        {
            int i => Math.Max(i, 0),
            float f when float.IsFinite(f) => (int)Math.Clamp(f, 0, 1000000000),
            _ => 0
        };

        private static Item[] Tokens(Character user, Offer offer) => user.Inventory?.FindAllItems(
            item => item.Prefab.Identifier == offer.Token && !item.Removed && !item.IsInRemoveQueue, recursive: true)
            .Take(offer.TokenCost).ToArray() ?? Array.Empty<Item>();

        private static bool RequirementMet(CampaignMode campaign, ContentXElement xml)
        {
            object actual = campaign.CampaignMetadata.GetValue(xml.GetAttributeIdentifier("key", Identifier.Empty));
            string condition = xml.GetAttributeString("condition", "eq true");
            var parts = condition.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2)
            {
                return false;
            }
            string op = parts[0].ToLowerInvariant(), text = parts[1].Trim();
            if (actual is int || actual is float)
            {
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double limit))
                {
                    return false;
                }
                double value = Convert.ToDouble(actual, CultureInfo.InvariantCulture);
                return op switch
                {
                    "eq" => value == limit,
                    "neq" => value != limit,
                    "lt" => value < limit,
                    "lte" => value <= limit,
                    "gt" => value > limit,
                    "gte" => value >= limit,
                    _ => false
                };
            }
            string valueText = actual?.ToString() ?? "false";
            bool equal = string.Equals(valueText, text, StringComparison.OrdinalIgnoreCase);
            return op == "eq" ? equal : op == "neq" && !equal;
        }

        private static Availability Check(CampaignMode campaign, Character user, Offer offer)
        {
            int round = offer.RoundLimit == 0 ? -1 : Math.Max(0, offer.RoundLimit - RoundCounts.GetValueOrDefault(offer.Stock));
            bool vipClaimed = offer.Vip && (vipPending || campaign.CampaignMetadata.GetValue(VipFlag) is true);
            int total = vipClaimed ? 0 : offer.CampaignLimit == 0 ? -1 : Math.Max(0, offer.CampaignLimit - CampaignCount(campaign, offer));
            var rep = campaign.GetFaction(offer.Faction)?.Reputation;
            float needed = Math.Max(offer.MinReputation, offer.ReputationCost);
            Result status = round == 0 || total == 0 ? Result.OutOfStock :
                offer.Requirements.Any(required => !RequirementMet(campaign, required)) ? Result.Locked :
                (offer.Vip && (rep == null || rep.Value <= 59)) || (needed > 0 && (rep == null || rep.Value < needed)) ? Result.Reputation :
                offer.Payment == "tokens" && Tokens(user, offer).Length < offer.TokenCost ? Result.Tokens :
                user.Inventory == null || Entity.Spawner == null ? Result.Unavailable : Result.Ready;
            return new Availability(round, total, status);
        }

        private static Result Buy(Item terminal, Character user, Offer offer)
        {
            if (!CanUse(terminal, user))
            {
                return Result.NoTerminal;
            }
            var campaign = (CampaignMode)GameMain.GameSession.GameMode;
            Result status = Check(campaign, user, offer).Status;
            if (status != Result.Ready)
            {
                return status;
            }
            if (offer.Vip)
            {
                if (!EventPrefab.Prefabs.TryGet(VipEvent, out EventPrefab prefab) ||
                    prefab.CreateInstance(GameMain.GameSession.EventManager.RandomSeed) is not ScriptedEvent grant)
                {
                    return Result.Unavailable;
                }
                GameMain.GameSession.EventManager.ActivateEvent(grant);
                vipPending = true;
            }
            else
            {
                if (offer.Payment == "tokens")
                {
                    foreach (Item token in Tokens(user, offer))
                    {
                        Entity.Spawner.AddItemToRemoveQueue(token);
                    }
                }
                if (offer.ReputationCost > 0)
                {
                    Reputation rep = campaign.GetFaction(offer.Faction).Reputation;
                    rep.SetReputation(rep.Value - offer.ReputationCost);
                }
                foreach (ItemPrefab good in offer.Goods)
                {
                    Entity.Spawner.AddItemToSpawnQueue(good, user.Inventory, spawnIfInventoryFull: true);
                }
            }
            if (offer.RoundLimit > 0)
            {
                RoundCounts[offer.Stock] = RoundCounts.GetValueOrDefault(offer.Stock) + 1;
            }
            if (offer.CampaignLimit > 0 && !offer.Vip)
            {
                campaign.CampaignMetadata.SetValue(SaveKey(offer), CampaignCount(campaign, offer) + 1);
            }
            return Result.Purchased;
        }

        private static Dictionary<Identifier, Availability> GetAvailability(Item terminal, Character user)
        {
            var campaign = (CampaignMode)GameMain.GameSession.GameMode;
            return GetCatalog(terminal).ToDictionary(offer => offer.Id, offer => Check(campaign, user, offer));
        }

#if SERVER
        private static void ReceiveRequest(IReadMessage message, Client client)
        {
            if (client?.Connection == null) { return; }
            Session session = Sessions.GetValue(client, _ => new Session());
            double now = Timing.TotalTime;
            if (now < session.NextRequest) { return; }
            session.NextRequest = now + .12;
            if (message.LengthBits - message.BitPosition < 56) { return; }
            byte op = message.ReadByte();
            ushort terminalId = message.ReadUInt16();
            uint serial = message.ReadUInt32();
            var terminal = Entity.FindEntityByID(terminalId) as Item;
            var user = client.Character;
            Result result = Result.NoTerminal;
            Dictionary<Identifier, Availability> view = null;
            if (CanUse(terminal, user))
            {
                result = Result.Ready;
                if (op == 0)
                {
                    session.Terminal = terminalId;
                    session.Serial = serial;
                }
                else if (op == 1 && session.Terminal == terminalId && serial != 0 && serial == session.Serial + 1 &&
                    message.LengthBits - message.BitPosition >= 16)
                {
                    session.Serial = serial;
                    ushort index = message.ReadUInt16();
                    var offers = GetCatalog(terminal);
                    result = Result.Unavailable;
                    if (index < offers.Length && message.LengthBits - message.BitPosition == 32 &&
                        message.ReadUInt32() == OfferSignature(offers[index]))
                    { result = Buy(terminal, user, offers[index]); }
                }
                else { result = Result.Retry; }
                view = GetAvailability(terminal, user);
            }
            var network = LuaCsSetup.Instance.NetworkingService;
            var reply = network.Start(ResponseId);
            reply.WriteUInt16(terminalId);
            reply.WriteUInt32(serial);
            reply.WriteByte((byte)result);
            reply.WriteUInt16((ushort)(view?.Count ?? 0));
            if (view != null)
            {
                foreach (Offer offer in GetCatalog(terminal))
                {
                    var available = view[offer.Id];
                    reply.WriteUInt32(OfferSignature(offer));
                    reply.WriteInt32(available.Round);
                    reply.WriteInt32(available.Campaign);
                    reply.WriteByte((byte)available.Status);
                }
            }
            network.SendToClient(reply, client.Connection);
        }
#endif

        private static uint OfferSignature(Offer offer)
        {
            uint hash = 2166136261u;
            string key = string.Join("|", offer.Id.Value, offer.Stock.Value, offer.Payment, offer.Faction.Value,
                offer.MinReputation.ToString(CultureInfo.InvariantCulture), offer.ReputationCost.ToString(CultureInfo.InvariantCulture),
                offer.Token.Value, offer.TokenCost, offer.RoundLimit, offer.CampaignLimit,
                string.Join(",", offer.Goods.Select(good => good.Identifier.Value)),
                string.Join(",", offer.Requirements.Select(e => e.GetAttributeString("key", "") + "=" +
                    e.GetAttributeString("condition", "eq true"))));
            foreach (char c in key)
            {
                hash = unchecked((hash ^ c) * 16777619u);
            }
            return hash;
        }
    }
}
