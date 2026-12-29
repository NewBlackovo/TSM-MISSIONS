using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using Barotrauma.LuaCs;
using Barotrauma.Networking;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using TSM.Runtime;

namespace TSM.Quartermaster
{
    public sealed partial class Requisition
    {
        private static readonly string[] Categories = { "equipment", "supplies", "services" };
        private static readonly Color Paper = new(231, 243, 238);
        private static readonly Color Muted = new(156, 181, 189);
        private static readonly Color Teal = new(89, 227, 205);
        private static readonly Color Red = new(252, 90, 89);
        private static readonly Color Brass = new(240, 196, 117);
        private static readonly List<(Rectangle Bounds, Action Click)> Controls = new();
        private static GUICustomComponent screen;
        private static Item active;
        private static Offer[] stock = Array.Empty<Offer>();
        private static Dictionary<Identifier, Availability> status = new();
        private static Offer selected;
        private static string category, subcategory;
        private static int page;
        private static uint serial;
        private static bool pending, zh;
        private static float age, transition;
        private static double sentAt;
        private static Result result;
        private static Texture2D panelMask, emblem;
        private static int[] categoryCounts;
        private static (string Text, Action Click)[] visibleRows = Array.Empty<(string, Action)>();
        private static bool rowsDirty;

        private static void InstallGui(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(GameScreen), "AddToGUIUpdateList", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(Requisition), nameof(AddScreen)));
        }

        internal static void Open(Item terminal)
        {
            if (!CanUse(terminal, Character.Controlled))
            {
                return;
            }
            if (ReferenceEquals(active, terminal))
            {
                Close();
                return;
            }
            Close();
            active = terminal;
            zh = GameSettings.CurrentConfig.Language.ToString().IndexOf("chinese", StringComparison.OrdinalIgnoreCase) >= 0;
            stock = GetCatalog(terminal);
            status.Clear();
            categoryCounts = Categories.Select(tab => stock.Where(o => o.Category == tab)
                .Select(o => (o.Subcategory, o.Product)).Distinct().Count()).ToArray();
            screen = new GUICustomComponent(new RectTransform(Vector2.One, GUI.Canvas), Draw, Update) { CanBeFocused = true };
            age = 0;
            Navigate(null, null);
            Request(null);
        }

        private static void Close()
        {
            if (screen != null)
            {
                screen.Visible = false;
                screen.RemoveFromGUIUpdateList(true);
                screen.RectTransform.Parent = null;
            }
            screen = null;
            active = null;
            pending = false;
            selected = null;
            Controls.Clear();
            panelMask?.Dispose();
            panelMask = null;
            emblem?.Dispose();
            emblem = null;
        }

        private static void AddScreen()
        {
            if (screen == null)
            {
                return;
            }
            if (Screen.Selected is not GameScreen || !CanUse(active, Character.Controlled) || GUIMessageBox.VisibleBox != null)
            {
                Close();
                return;
            }
            screen.AddToGUIUpdateList();
        }

        private static void Navigate(string toCategory, string toSubcategory)
        {
            category = toCategory;
            subcategory = toSubcategory;
            selected = null;
            page = 0;
            transition = 0;
            rowsDirty = true;
        }

        private static void Back()
        {
            if (selected != null)
            {
                selected = null;
                transition = 0;
                rowsDirty = true;
            }
            else if (subcategory != null)
            {
                Navigate(category, null);
            }
            else if (category != null)
            {
                Navigate(null, null);
            }
            else
            {
                Close();
            }
        }

        private static void Request(Offer offer)
        {
            if (pending || active == null || (offer != null && Timing.TotalTime - sentAt < .15))
            {
                return;
            }
            Item terminal = active;
            var user = Character.Controlled;
            if (!CanUse(terminal, user))
            {
                Close();
                return;
            }
            pending = true;
            rowsDirty = true;
            sentAt = Timing.TotalTime;
            if (++serial == 0)
            {
                serial = 1;
            }
            if (GameMain.Client == null)
            {
                result = offer == null ? Result.Ready : Buy(terminal, user, offer);
                status = GetAvailability(terminal, user);
                pending = false;
                return;
            }
            TsmNetwork.SendToServer(TsmChannels.StoreRequest, message =>
            {
                message.WriteByte(offer == null ? (byte)0 : (byte)1);
                message.WriteUInt16(terminal.ID);
                message.WriteUInt32(serial);
                if (offer != null)
                {
                    message.WriteUInt16((ushort)Array.IndexOf(stock, offer));
                    message.WriteUInt32(OfferSignature(offer));
                }
            });
        }

        private static void ReceiveView(IReadMessage message)
        {
            var packet = new TsmPacketReader(message, TsmChannels.StoreView.Name);
            if (active == null || packet.RemainingBits < 72)
            {
                return;
            }
            ushort id = packet.ReadUInt16();
            uint request = packet.ReadUInt32();
            if (id != active.ID || request != serial)
            {
                return;
            }
            result = (Result)packet.ReadByte();
            ushort length = packet.ReadUInt16();
            pending = false;
            rowsDirty = true;
            if (result == Result.NoTerminal)
            {
                Close();
                return;
            }
            status = new Dictionary<Identifier, Availability>();
            if (length != stock.Length || packet.RemainingBits != length * 104)
            {
                result = Result.Unavailable;
                return;
            }
            for (int i = 0; i < length; i++)
            {
                uint key = packet.ReadUInt32();
                int round = packet.ReadInt32();
                int campaign = packet.ReadInt32();
                Result available = (Result)packet.ReadByte();
                if (key == OfferSignature(stock[i]))
                {
                    status[stock[i].Id] = new Availability(round, campaign, available);
                }
            }
            packet.ExpectEnd();
            if (status.Count != stock.Length)
            {
                result = Result.Unavailable;
            }
        }

        private static void Update(float delta, GUICustomComponent self)
        {
            age += Math.Min(.05f, delta);
            transition += Math.Min(.05f, delta);
            if (PlayerInput.KeyHit(Keys.Escape))
            {
                Back();
                return;
            }
            if (pending && Timing.TotalTime - sentAt > 3)
            {
                pending = false;
                result = Result.Retry;
                status.Clear();
                rowsDirty = true;
            }
            if (age < .12f || !PlayerInput.PrimaryMouseButtonClicked())
            {
                return;
            }
            Point mouse = PlayerInput.MousePosition.ToPoint();
            for (int i = Controls.Count - 1; i >= 0; i--)
            {
                if (!Controls[i].Bounds.Contains(mouse))
                {
                    continue;
                }
                Controls[i].Click();
                break;
            }
        }

        private static string Tx(string cn, string en) => zh ? cn : en;
        private static string Category(string value) => value switch
        {
            "equipment" => Tx("装备", "Equipment"),
            "supplies" => Tx("补给", "Supplies"),
            "services" => Tx("服务", "Services"),
            _ => Tx("军需终端", "Requisition")
        };
        private static string NameOf(Offer o) => (zh ? o.Zh : o.En) is string label && label.Length > 0
            ? label : o.Goods.FirstOrDefault()?.Name.Value ?? o.Id.Value;
        private static string SubOf(Offer o) => zh ? o.SubZh : o.SubEn;
        private static string Price(Offer o) => o.Payment switch
        {
            "vip" => Tx("声望 > 59", "Reputation > 59"),
            "tokens" => Tx("消耗 ", "Costs ") + o.TokenCost + " × " +
                (ItemPrefab.Prefabs.TryGet(o.Token, out var prefab) ? prefab.Name.Value : o.Token.Value),
            _ => Tx("扣除声望 ", "Reputation cost ") + o.ReputationCost
        };
        private static string Limit(int left) => left < 0 ? Tx("不限", "Unlimited") : left.ToString();
        private static string ResultText(Result value) => value switch
        {
            Result.Purchased => Tx("兑换已登记", "Exchange accepted"),
            Result.Retry => Tx("未收到最新库存，请刷新", "Stock response expired. Refresh."),
            Result.OutOfStock => Tx("兑换次数已用完", "Purchase limit reached"),
            Result.Reputation => Tx("声望未达到要求", "Reputation requirement unmet"),
            Result.Tokens => Tx("携带的兑换材料不足", "Required items missing"),
            Result.Locked => Tx("尚未满足前置条件", "Prerequisite unmet"),
            Result.Unavailable => Tx("项目不可用或两端目录不同", "Unavailable or catalog mismatch"),
            _ => ""
        };

        private static void Draw(SpriteBatch batch, GUICustomComponent self)
        {
            if (active == null)
            {
                return;
            }
            Controls.Clear();
            Rectangle view = self.Rect;
            float alpha = MathHelper.Clamp(age / .19f, 0f, 1f);
            int width = Math.Min(1000, view.Width - 36), height = Math.Min(570, view.Height - 32);
            Rectangle panel = new(view.Center.X - width / 2, view.Center.Y - height / 2 + (int)((1 - alpha) * 14), width, height);
            if (width < 420 || height < 300)
            {
                return;
            }
            Fill(batch, view, new Color(2, 8, 13) * (.77f * alpha));
            if (panelMask == null)
            {
                const int size = 96;
                panelMask = new Texture2D(batch.GraphicsDevice, size, size);
                var pixels = new Color[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        if (x + y < 3 || (size - 1 - x) + (size - 1 - y) < 4)
                        {
                            continue;
                        }
                        pixels[y * size + x] = Color.White;
                    }
                panelMask.SetData(pixels);
            }
            batch.Draw(panelMask, panel, new Color(21, 57, 66) * alpha);
            var inner = panel;
            inner.Inflate(-2, -2);
            batch.Draw(panelMask, inner, new Color(9, 22, 31) * alpha);
            int x0 = panel.X + 25, y0 = panel.Y + 16, span = width - 50;
            emblem ??= MakeEmblem(batch.GraphicsDevice);
            batch.Draw(emblem, new Rectangle(x0, y0, 43, 38), Color.White * alpha);
            Text(batch, Tx("奇迹之海", "THE SEA OF MIRACLES"), x0 + 56, y0 + 7, span - 150, Teal * alpha, .8f);
            Text(batch, Tx("军需终端", "REQUISITION TERMINAL"), x0 + 56, y0 + 31, span - 150, Paper * alpha, 1.08f);
            Button(batch, new Rectangle(panel.Right - 103, y0, 76, 35), Tx("关闭  ×", "Close  ×"), Close, Red, alpha);
            int navY = panel.Y + 78;
            int tabWidth = (span - 16) / 3;
            for (int i = 0; i < Categories.Length; i++)
            {
                string tab = Categories[i];
                int count = categoryCounts[i];
                Button(batch, new Rectangle(x0 + i * (tabWidth + 8), navY, tabWidth, 43),
                    Category(tab) + "   " + count, () => Navigate(tab, null), tab == category ? Brass : Teal, alpha, tab == category);
            }
            int crumbY = navY + 54;
            var subOffer = stock.FirstOrDefault(o => o.Category == category && o.Subcategory == subcategory);
            string trail = category == null ? Tx("选择商品分类", "Select a department") :
                Category(category) + (subOffer == null ? "" : "  /  " + SubOf(subOffer)) +
                (selected == null ? "" : "  /  " + NameOf(selected));
            Text(batch, trail, x0, crumbY + 14, span - 92, Muted * alpha, .87f);
            if (category != null)
            {
                Button(batch, new Rectangle(panel.Right - 103, crumbY, 76, 28), Tx("返回", "Back"), Back, Teal, alpha);
            }
            int top = crumbY + 37, footerY = panel.Bottom - 44;
            float listAlpha = alpha * MathHelper.Clamp(transition / .12f, .25f, 1f);
            if (rowsDirty)
            {
                BuildRows();
            }
            if (category != null)
            {
                int listX = selected == null ? x0 : x0 + span * 38 / 100;
                if (selected != null)
                {
                    Text(batch, Tx("交付内容", "DELIVERY"), x0, top + 10, listX - x0 - 15, Teal * listAlpha, .8f);
                    Text(batch, delivery, x0, top + 36, listX - x0 - 16, Paper * listAlpha);
                    for (int i = 0; i < gates.Length; i++)
                    {
                        Text(batch, gates[i], x0, top + 64 + 24 * i, listX - x0 - 17, Muted * listAlpha, .82f);
                    }
                }
                Rows(batch, visibleRows, listX, top, panel.Right - 25 - listX, footerY, listAlpha);
            }
            Fill(batch, new Rectangle(x0, footerY, span, 1), new Color(63, 89, 97) * alpha);
            string feedback = pending ? Tx("正在查询终端…", "Contacting terminal…") : ResultText(result);
            Text(batch, feedback, x0, footerY + 22, span - 95, (result == Result.Purchased ? Teal : Brass) * alpha, .85f);
            Button(batch, new Rectangle(panel.Right - 103, footerY + 7, 76, 29), Tx("刷新", "Refresh"),
                pending ? null : () => Request(null), Teal, alpha);
        }

        private static string delivery;
        private static string[] gates = Array.Empty<string>();

        private static void BuildRows()
        {
            rowsDirty = false;
            var categoryStock = stock.Where(o => o.Category == category);
            if (subcategory == null)
            {
                visibleRows = categoryStock.GroupBy(o => o.Subcategory)
                    .Select(group => (SubOf(group.First()) + "   " + group.Select(o => o.Product).Distinct().Count(),
                        (Action)(() => Navigate(category, group.Key)))).ToArray();
                return;
            }
            var subStock = categoryStock.Where(o => o.Subcategory == subcategory);
            if (selected == null)
            {
                visibleRows = subStock.GroupBy(o => o.Product).Select(g => g.First())
                    .Select(o => (NameOf(o) + "   ›", (Action)(() =>
                    {
                        selected = o;
                        page = 0;
                        transition = 0;
                        rowsDirty = true;
                    }))).ToArray();
                return;
            }
            var offers = subStock.Where(o => o.Product == selected.Product).ToArray();
            delivery = selected.Vip ? Tx("招募蚍蜉护卫", "Recruit the Pifu bodyguard") :
                string.Join(" · ", selected.Goods.Select(g => g.Name.Value));
            gates = offers.SelectMany(o => o.Requirements)
                .Select(r => r.GetAttributeString(zh ? "label" : "labelen", Tx("有前置条件", "Prerequisite applies")))
                .Distinct().Take(3).ToArray();
            visibleRows = offers.Select(o =>
            {
                status.TryGetValue(o.Id, out Availability available);
                string counts = available == null ? "" :
                    "  ·  " + Tx("本轮 ", "Round ") + Limit(available.Round) + "  /  " + Tx("整档 ", "Campaign ") + Limit(available.Campaign);
                string gate = o.Vip || o.MinReputation <= 0 ? "" : "  ·  " + Tx("门槛 ", "Minimum ") + o.MinReputation;
                string lockReason = available == null || available.Status == Result.Ready ? "" :
                    "  ·  " + ResultText(available.Status);
                Action buy = !pending && available?.Status == Result.Ready ? () => Request(o) : null;
                return ((buy != null ? Tx("兑换  ", "Exchange  ") : "") + Price(o) + gate + counts + lockReason, buy);
            }).ToArray();
        }

        private static void Rows(SpriteBatch batch, (string Text, Action Click)[] rows,
            int x, int y, int width, int footer, float alpha)
        {
            int size = Math.Max(1, (footer - y - 36) / 39);
            int last = Math.Max(0, (rows.Length - 1) / size);
            page = Math.Clamp(page, 0, last);
            if (rows.Length == 0)
            {
                Text(batch, Tx("暂无商品", "No products listed"), x, y + 16, width, Muted * alpha);
            }
            for (int offset = 0; offset < size && page * size + offset < rows.Length; offset++)
            {
                var row = rows[page * size + offset];
                Button(batch, new Rectangle(x, y + offset * 39, width, 34), row.Text, row.Click, Teal, alpha);
            }
            if (last == 0)
            {
                return;
            }
            int bottom = footer - 30;
            Button(batch, new Rectangle(x, bottom, 56, 26), "‹", page > 0 ? () => page-- : null, Teal, alpha);
            Text(batch, (page + 1) + " / " + (last + 1), x + 68, bottom + 12, 95, Muted * alpha, .83f);
            Button(batch, new Rectangle(x + 128, bottom, 56, 26), "›", page < last ? () => page++ : null, Teal, alpha);
        }

        private static void Button(SpriteBatch batch, Rectangle bounds, string text, Action click, Color accent,
            float alpha, bool activeTab = false)
        {
            bool hovering = click != null && bounds.Contains(PlayerInput.MousePosition.ToPoint());
            Fill(batch, bounds, (hovering || activeTab ? new Color(36, 71, 79) : new Color(18, 38, 48)) * alpha);
            Fill(batch, new Rectangle(bounds.X, bounds.Y, hovering ? 4 : 2, bounds.Height),
                (click == null ? Muted * .4f : accent) * alpha);
            Text(batch, text, bounds.X + 10, bounds.Center.Y, bounds.Width - 18, (click == null ? Muted : Paper) * alpha, .95f);
            if (click != null)
            {
                Controls.Add((bounds, click));
            }
        }

        private static Texture2D MakeEmblem(GraphicsDevice device)
        {
            const int width = 129, height = 115;
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float u = (x + .5f) * 645f / width;
                    float v = (y + .5f) * 573f / height;
                    float slash = 263f - 259f * v / 428f;
                    bool diagonal = v <= 428f && u >= slash && u <= slash + 139f;
                    bool triangle = v >= 242f && v <= 378f && u >= 324f + v - 242f && u <= 460f;
                    bool bars = (v >= 468f && u <= 436f) || u >= 528f;
                    pixels[y * width + x] = triangle ? Red : diagonal || bars ? Color.White : Color.Transparent;
                }
            var texture = new Texture2D(device, width, height);
            texture.SetData(pixels);
            return texture;
        }

        private static void Fill(SpriteBatch batch, Rectangle area, Color tone) => GUI.DrawRectangle(batch, area, tone, true);

        private static void Text(SpriteBatch batch, string text, int x, int centerY, int width, Color color, float max = 1)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            var font = GUIStyle.Font;
            Vector2 size = font.MeasureString(text);
            float scale = Math.Min(max, width / Math.Max(1f, size.X));
            font.DrawString(batch, text, new Vector2(x, centerY - size.Y * scale / 2), color, 0f, Vector2.Zero,
                scale, SpriteEffects.None, 0f);
        }
    }
}
