using System;
using System.Collections.Generic;

namespace TSM.WeaponAttachments
{
    // 肘击只认明确列出的物品。手枪文件里也有冲锋枪，wm_rifle 还包括射手步枪。
    // 本表同时用于客户端、单机、NPC 和服务器。姿势文件不能给其他物品开放肘击。
    internal static class ButtstrokeWeapons
    {
        internal enum Kind { None, Pistol, Rifle, Shotgun }

        private static readonly Dictionary<string, Kind> Classes = Build();

        private static Dictionary<string, Kind> Build()
        {
            var map = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
            void Add(Kind kind, params string[] ids)
            {
                foreach (var id in ids) map.Add(id, kind);
            }

            Add(Kind.Pistol,
                "revolver", "handcannon", "machinepistol",
                "tsm_92_pistols", "tsm_m93r_pistols", "tsm_1911_pistols", "tsm_glock18_pistols",
                "tsm_de_handgun", "tsm_m500", "tsm_jm", "tsm_mr74", "tsm_usp45_pistols",
                "tsm_grey_pupils", "tsmmissions_Icarus");

            Add(Kind.Shotgun,
                "shotgun", "shotgununique", "autoshotgun",
                "tsm_fkj_aa12", "tsm_sg", "tsm_fkj_striker4", "tsm_fkj_saiga12", "tsm_fkj_origin12",
                "tsm_lm_ks23", "tsm_fpss", "tsm_lm_spas12", "tsm_m1014", "tsm_ksg", "tsm_lm_dp12",
                "tsm_lm_ecs12", "tsm_lm_gen12", "tsm_qbs", "tsm_qba221", "tsm_qbs_hand",
                "tsmmissions_hx870", "tsmmissions_hxl_ju");

            // 普通步枪。共影、QBU-191、M110、HK417、MK14 等射手步枪及狙击步枪不在此列。
            Add(Kind.Rifle,
                "rifle", "assaultrifle",
                "tsm_thbq", "tsm_zc", "tsm_fy", "tsm_advanced_95", "tsm_advanced_03", "tsm_qbz_191",
                "tsm_lm_l85a2", "tsm_lm_famas", "tsm_lm_aug", "tsm_lm_tavor21", "tsm_lm_vhs2",
                "tsm_lm_mdr", "tsm_lm_rm277", "tsm_lm_m16", "tsm_lm_m16a4", "tsm_lm_car15",
                "tsm_lm_m4", "tsm_lm_hk416", "tsm_lm_mcx", "tsm_lm_mk18", "tsm_lm_g36c",
                "tsm_lm_g36ka4", "tsm_lm_hk433", "tsm_honeybadger", "tsm_lm_czbren3", "tsm_lm_mcxxws",
                "tsm_lm_ar15", "tsm_lm_mdr_c", "tsm_lm_scarh", "tsm_lm_drh", "tsm_lm_cz805a1",
                "tsm_lm_cz806", "tsm_lm_ash12", "tsm_scarl", "tsm_m7",
                "tsm_fkj_ak74u", "tsm_fkj_ak74", "tsm_fkj_ak105", "tsm_fkj_akm", "tsm_fkj_ak103",
                "tsm_fkj_ak12", "tsm_fkj_fal", "tsm_fkj_g3a4", "tsm_fkj_ace52", "tsm_fkj_sg553",
                "tsm_fkj_sks", "tsm_fkj_asval", "tsm_fkj_9a91", "tsm_fkj_sr3m", "tsm_fkj_groza",
                "tsm_fkj_ak103_l", "tsm_fkj_ak105_l", "tsm_fkj_an94", "tsm_fkj_am17", "tsm_fkj_jq430",
                "tsm_fkj_561a", "tsm_fkj_a545", "tsm_holiday_g11", "tsm_holiday_192", "tsm_holiday_type56",
                "tsm_81", "tsm_ots11", "tsm_m1",
                // AI 换弹种的 variantof 物品拥有独立 ID。仅列出普通步枪，共影及其燃素版仍属射手步枪。
                "tsm_thbq_ai_drum", "tsm_thbq_ai_sulphuriteshard", "tsm_thbq_ai_fulgurium",
                "tsm_zc_physicorium", "tsm_zc_burn", "tsm_fy_burn", "tsm_fy_physicorium", "tsm_fkj_akm_ai",
                "tsm_fkj_ak103_ai", "tsm_fkj_ak105_ai", "tsm_lm_czbren3_ai", "tsm_lm_g36c_ai", "tsm_lm_scarh_ai");
            return map;
        }

        internal static Kind Classify(string id) =>
            id != null && Classes.TryGetValue(id, out var kind) ? kind : Kind.None;
    }
}
