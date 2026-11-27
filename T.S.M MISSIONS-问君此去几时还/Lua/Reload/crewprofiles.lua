return {
    ["tsm_grey_pupils"] = {
        ["name"] = "灰瞳",
        ["source"] = "npc/lerentine/lerentine_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0,
                ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/pistols_reload.ogg",
                        ["volume"] = "0.7",
                        ["range"] = "250",
                        ["asset"] = "Lua/Reload/Audio/7b27116a502fd34d.ogg",
                        ["seconds"] = 0.800792,
                        ["markers"] = {0.17, 0.4, 0.63}
                    }
                },
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.6,
                ["pose"] = {},
                ["conditions"] = {},
                ["finish"] = true,
                ["sounds"] = {},
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"handcannonammo"},
                ["events"] = {
                    {
                        ["time"] = 0,
                        ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/pistols_reload.ogg",
                                ["volume"] = "0.7",
                                ["range"] = "250",
                                ["asset"] = "Lua/Reload/Audio/7b27116a502fd34d.ogg",
                                ["seconds"] = 0.800792,
                                ["markers"] = {0.17, 0.4, 0.63}
                            }
                        },
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.6,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "0,-10",
                ["independent"] = false,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["tsm_handcannonround"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_copper"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_50"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_44"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_357"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1}
        },
        ["looseSlots"] = nil,
        ["sequential"] = true
    },
    ["tsmmissions_Icarus"] = {
        ["name"] = "伊卡洛斯",
        ["source"] = "npc/suger/suger_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0,
                ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/pistols_reload.ogg",
                        ["volume"] = "0.7",
                        ["range"] = "250",
                        ["asset"] = "Lua/Reload/Audio/7b27116a502fd34d.ogg",
                        ["seconds"] = 0.800792,
                        ["markers"] = {0.17, 0.4, 0.63}
                    }
                },
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.6,
                ["pose"] = {},
                ["conditions"] = {},
                ["finish"] = true,
                ["sounds"] = {},
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"handcannonammo"},
                ["events"] = {
                    {
                        ["time"] = 0,
                        ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/pistols_reload.ogg",
                                ["volume"] = "0.7",
                                ["range"] = "250",
                                ["asset"] = "Lua/Reload/Audio/7b27116a502fd34d.ogg",
                                ["seconds"] = 0.800792,
                                ["markers"] = {0.17, 0.4, 0.63}
                            }
                        },
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.6,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "0,-10",
                ["independent"] = false,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["tsm_handcannonround"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_copper"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_50"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_44"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_handcannonround_357"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1}
        },
        ["looseSlots"] = nil,
        ["sequential"] = true
    },
    ["tsmmissions_hx870"] = {
        ["name"] = "幻灭870",
        ["source"] = "npc/hxl/hxl_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0,
                ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/shotgun_reload_01.ogg",
                        ["volume"] = "0.7",
                        ["range"] = "250",
                        ["asset"] = "Lua/Reload/Audio/c7ec2d83d8160e62.ogg",
                        ["seconds"] = 1.250208,
                        ["markers"] = {0.1, 0.52, 0.75, 1.08}
                    }
                },
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.65,
                ["pose"] = {},
                ["conditions"] = {},
                ["finish"] = true,
                ["sounds"] = {},
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"shotgunammo"},
                ["events"] = {
                    {
                        ["time"] = 0,
                        ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/shotgun_reload_01.ogg",
                                ["volume"] = "0.7",
                                ["range"] = "250",
                                ["asset"] = "Lua/Reload/Audio/c7ec2d83d8160e62.ogg",
                                ["seconds"] = 1.250208,
                                ["markers"] = {0.1, 0.52, 0.75, 1.08}
                            }
                        },
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.65,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = true,
                ["magpos"] = "0,-10",
                ["independent"] = true,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["tsm_12_ld"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_ld_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_bs"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_bs_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_jx"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_apdt"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_lx"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_lx_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_hz"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_hz_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_sabot"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_bg"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_slience"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1}
        },
        ["looseSlots"] = {["0"] = 1},
        ["sequential"] = true
    },
    ["tsmmissions_hxl_ju"] = {
        ["name"] = "懅",
        ["source"] = "npc/hxl/hxl_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0,
                ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/shotgun_reload_01.ogg",
                        ["volume"] = "0.7",
                        ["range"] = "250",
                        ["asset"] = "Lua/Reload/Audio/c7ec2d83d8160e62.ogg",
                        ["seconds"] = 1.250208,
                        ["markers"] = {0.1, 0.52, 0.75, 1.08}
                    }
                },
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.65,
                ["pose"] = {},
                ["conditions"] = {},
                ["finish"] = true,
                ["sounds"] = {},
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"shotgunammo"},
                ["events"] = {
                    {
                        ["time"] = 0,
                        ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/shotgun_reload_01.ogg",
                                ["volume"] = "0.7",
                                ["range"] = "250",
                                ["asset"] = "Lua/Reload/Audio/c7ec2d83d8160e62.ogg",
                                ["seconds"] = 1.250208,
                                ["markers"] = {0.1, 0.52, 0.75, 1.08}
                            }
                        },
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.65,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = true,
                ["magpos"] = "0,-10",
                ["independent"] = true,
                ["authoredHands"] = false
            },
            {
                ["tokens"] = {"flashlight"},
                ["events"] = {
                    {
                        ["time"] = 0,
                        ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "45"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/shotgun_reload_01.ogg",
                                ["volume"] = "0.7",
                                ["range"] = "250",
                                ["asset"] = "Lua/Reload/Audio/c7ec2d83d8160e62.ogg",
                                ["seconds"] = 1.250208,
                                ["markers"] = {0.1, 0.52, 0.75, 1.08}
                            }
                        },
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.65,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "33,2",
                ["independent"] = false,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["tsm_12_ld"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_ld_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_bs"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_bs_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_jx"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_apdt"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_lx"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_lx_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_hz"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_hz_ss"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_sabot"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_bg"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_12_slience"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1}
        },
        ["looseSlots"] = {["0"] = 1},
        ["sequential"] = true
    },
    ["tsm_m200"] = {
        ["name"] = "M200“干预者”原型高精狙击步枪",
        ["source"] = "npc/yan/yan_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0.0,
                ["pose"] = {["holdpos"] = "10,-25", ["holdangle"] = "70"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.0,
                ["pose"] = {},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/sniper_reload1.ogg",
                        ["type"] = "OnInserted",
                        ["range"] = "200.0",
                        ["loop"] = "false",
                        ["volume"] = "0.7",
                        ["asset"] = "Lua/Reload/Audio/c14204eb12f6fbda.ogg",
                        ["seconds"] = 4.004,
                        ["markers"] = {0.12, 1.45, 2.68, 3.58}
                    }
                },
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 4.05,
                ["pose"] = {["holdpos"] = "70,-5", ["holdangle"] = "-45"},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                ["finish"] = true,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"tsm_1036_77_mag"},
                ["events"] = {
                    {
                        ["time"] = 0.0,
                        ["pose"] = {["holdpos"] = "10,-25", ["holdangle"] = "70"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.0,
                        ["pose"] = {},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/sniper_reload1.ogg",
                                ["type"] = "OnInserted",
                                ["range"] = "200.0",
                                ["loop"] = "false",
                                ["volume"] = "0.7",
                                ["asset"] = "Lua/Reload/Audio/c14204eb12f6fbda.ogg",
                                ["seconds"] = 4.004,
                                ["markers"] = {0.12, 1.45, 2.68, 3.58}
                            }
                        },
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 4.05,
                        ["pose"] = {["holdpos"] = "70,-5", ["holdangle"] = "-45"},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "-23,-4",
                ["independent"] = false,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["tsm_1036_77_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 2}
        },
        ["looseSlots"] = nil,
        ["sequential"] = false
    },
    ["tsm_scarl"] = {
        ["name"] = "SCAR- L CQC轻型突击步枪",
        ["source"] = "npc/yan/yan_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0.0,
                ["pose"] = {["holdpos"] = "20,-20", ["holdangle"] = "70"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.0,
                ["pose"] = {},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/reload_2_5.ogg",
                        ["type"] = "OnInserted",
                        ["range"] = "200.0",
                        ["loop"] = "false",
                        ["volume"] = "0.7",
                        ["asset"] = "Lua/Reload/Audio/2c7ed07ee13498f7.ogg",
                        ["seconds"] = 2.535854,
                        ["markers"] = {0.9, 1.34, 1.68, 2.2600000000000002}
                    }
                },
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 2.5,
                ["pose"] = {["holdpos"] = "60,10", ["holdangle"] = "-50"},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                ["finish"] = true,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"556mag"},
                ["events"] = {
                    {
                        ["time"] = 0.0,
                        ["pose"] = {["holdpos"] = "20,-20", ["holdangle"] = "70"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.0,
                        ["pose"] = {},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/reload_2_5.ogg",
                                ["type"] = "OnInserted",
                                ["range"] = "200.0",
                                ["loop"] = "false",
                                ["volume"] = "0.7",
                                ["asset"] = "Lua/Reload/Audio/2c7ed07ee13498f7.ogg",
                                ["seconds"] = 2.535854,
                                ["markers"] = {0.9, 1.34, 1.68, 2.2600000000000002}
                            }
                        },
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 2.5,
                        ["pose"] = {["holdpos"] = "60,10", ["holdangle"] = "-50"},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "8,-10",
                ["independent"] = false,
                ["authoredHands"] = false
            },
            {
                ["tokens"] = {"grenade"},
                ["events"] = {
                    {
                        ["time"] = 0,
                        ["pose"] = {["holdpos"] = "30,-25", ["holdangle"] = "40"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/shotgun_reload_ar_1_2.ogg",
                                ["volume"] = ".7",
                                ["range"] = "250",
                                ["asset"] = "Lua/Reload/Audio/4ce2e71a7ae4ee60.ogg",
                                ["seconds"] = 1.256281,
                                ["markers"] = {0.09, 0.38, 0.85, 1.1}
                            }
                        },
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 1.2,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "0,-10",
                ["independent"] = true,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["lm_556_fulgurium_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_556_physicorium_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_556_sulphuriteshard_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_556_incendium_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_556_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_556kr_mag"] = {["group"] = 1, ["kind"] = "extended", ["extra"] = 0.2, ["score"] = 1},
            ["lm_556kr_drum"] = {["group"] = 1, ["kind"] = "drum", ["extra"] = 0.4, ["score"] = 1},
            ["lm_556cj_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_556cj_krmag"] = {["group"] = 1, ["kind"] = "extended", ["extra"] = 0.2, ["score"] = 1},
            ["lm_556cj_drum"] = {["group"] = 1, ["kind"] = "drum", ["extra"] = 0.4, ["score"] = 1},
            ["lm_556gb_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_teargas_grenade"] = {["group"] = 2, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_grenade_heat"] = {["group"] = 2, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_grenade_fire"] = {["group"] = 2, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_ai_grenade_ammo"] = {["group"] = 2, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["tsm_sticky_grenade_ammo"] = {["group"] = 2, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1}
        },
        ["looseSlots"] = nil,
        ["sequential"] = false
    },
    ["tsm_usp45_pistols"] = {
        ["name"] = "USP45消音手枪",
        ["source"] = "npc/yan/yan_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0.0,
                ["pose"] = {},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.0,
                ["pose"] = {},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/pistols_reload.ogg",
                        ["type"] = "OnInserted",
                        ["range"] = "200.0",
                        ["loop"] = "false",
                        ["volume"] = "0.7",
                        ["asset"] = "Lua/Reload/Audio/7b27116a502fd34d.ogg",
                        ["seconds"] = 0.800792,
                        ["markers"] = {0.17, 0.4, 0.63}
                    }
                },
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.75,
                ["pose"] = {},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                ["finish"] = true,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"tsm_1143_mag"},
                ["events"] = {
                    {
                        ["time"] = 0.0,
                        ["pose"] = {},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.0,
                        ["pose"] = {},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/pistols_reload.ogg",
                                ["type"] = "OnInserted",
                                ["range"] = "200.0",
                                ["loop"] = "false",
                                ["volume"] = "0.7",
                                ["asset"] = "Lua/Reload/Audio/7b27116a502fd34d.ogg",
                                ["seconds"] = 0.800792,
                                ["markers"] = {0.17, 0.4, 0.63}
                            }
                        },
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.75,
                        ["pose"] = {},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "-16.2,-2",
                ["independent"] = false,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["tsm_1143_mag"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 2}
        },
        ["looseSlots"] = nil,
        ["sequential"] = false
    },
    ["tsm_m7"] = {
        ["name"] = "联盟M7战斗步枪",
        ["source"] = "npc/chris/chris_items.xml",
        ["baseline"] = {
            {
                ["time"] = 0.0,
                ["pose"] = {["holdpos"] = "20,-30", ["holdangle"] = "70"},
                ["conditions"] = {},
                ["finish"] = false,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 0.0,
                ["pose"] = {},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                ["finish"] = false,
                ["sounds"] = {
                    {
                        ["file"] = "%ModDir%/items/weapons/reload_ogg/reload_2_4.ogg",
                        ["type"] = "OnInserted",
                        ["range"] = "200.0",
                        ["loop"] = "false",
                        ["volume"] = "0.7",
                        ["asset"] = "Lua/Reload/Audio/9da4992f021ec28e.ogg",
                        ["seconds"] = 2.369021,
                        ["markers"] = {0.34, 1.1300000000000001, 1.54, 2.13}
                    }
                },
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            },
            {
                ["time"] = 2.4,
                ["pose"] = {["holdpos"] = "60,0", ["holdangle"] = "-35"},
                ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                ["finish"] = true,
                ["sounds"] = {},
                ["condition"] = nil,
                ["set"] = true,
                ["particles"] = {}
            }
        },
        ["groups"] = {
            {
                ["tokens"] = {"68_51mag"},
                ["events"] = {
                    {
                        ["time"] = 0.0,
                        ["pose"] = {["holdpos"] = "20,-30", ["holdangle"] = "70"},
                        ["conditions"] = {},
                        ["finish"] = false,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 0.0,
                        ["pose"] = {},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["isactive"] = "eq true"}}},
                        ["finish"] = false,
                        ["sounds"] = {
                            {
                                ["file"] = "%ModDir%/items/weapons/reload_ogg/reload_2_4.ogg",
                                ["type"] = "OnInserted",
                                ["range"] = "200.0",
                                ["loop"] = "false",
                                ["volume"] = "0.7",
                                ["asset"] = "Lua/Reload/Audio/9da4992f021ec28e.ogg",
                                ["seconds"] = 2.369021,
                                ["markers"] = {0.34, 1.1300000000000001, 1.54, 2.13}
                            }
                        },
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    },
                    {
                        ["time"] = 2.4,
                        ["pose"] = {["holdpos"] = "60,0", ["holdangle"] = "-35"},
                        ["conditions"] = {{["kind"] = "conditional", ["attrs"] = {["maxchargetime"] = "eq 999"}}},
                        ["finish"] = true,
                        ["sounds"] = {},
                        ["condition"] = nil,
                        ["set"] = true,
                        ["particles"] = {}
                    }
                },
                ["loose"] = false,
                ["magpos"] = "-13,-8",
                ["independent"] = false,
                ["authoredHands"] = false
            }
        },
        ["ammo"] = {
            ["lm_68_51_magazine"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_68_51_mag_kr"] = {["group"] = 1, ["kind"] = "extended", ["extra"] = 0.2, ["score"] = 1},
            ["lm_68_51ap_magazine"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1},
            ["lm_68_51ap_krmagazine"] = {["group"] = 1, ["kind"] = "extended", ["extra"] = 0.2, ["score"] = 1},
            ["lm_68_51kj_magazine"] = {["group"] = 1, ["kind"] = "normal", ["extra"] = 0, ["score"] = 1}
        },
        ["looseSlots"] = nil,
        ["sequential"] = false
    }
}
