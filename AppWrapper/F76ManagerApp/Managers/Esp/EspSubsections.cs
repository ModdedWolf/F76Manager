using System;
using System.Collections.Generic;
using System.Linq;

namespace F76ManagerApp.Managers.Esp
{
    public sealed class EspSubsection
    {
        public string Id { get; init; } = "";
        public string Label { get; init; } = "";
        public int Count { get; init; }
    }

    /// <summary>
    /// Classifies ESP catalog entries into helpful per-category subsections
    /// (e.g. World Objects -> Treasure / Dig Spots, Activators, Keys, Containers, etc.)
    /// without requiring a catalog rescan.
    /// </summary>
    public static class EspSubsections
    {
        public static (string Id, string Label) Classify(EspEntry entry)
        {
            if (entry == null) return ("other", "Other");
            string cat = (entry.Category ?? "").Trim().ToLowerInvariant();
            string rt = (entry.RecordType ?? "").Trim().ToUpperInvariant();
            string name = (entry.Name ?? "").ToLowerInvariant();
            string edid = (entry.EditorId ?? "").ToLowerInvariant();
            string mesh = entry.Parts != null && entry.Parts.Count > 0
                ? string.Join(" ", entry.Parts.Take(3).Select(p => (p.Mesh ?? "").ToLowerInvariant()))
                : "";
            string hay = $"{name} {edid} {mesh}";

            return cat switch
            {
                "world_objects" => ClassifyWorldObject(rt, hay),
                "loot_spots" => ClassifyLootSpot(rt, hay),
                "bosses" => ClassifyBoss(hay),
                "enemies" or "event_enemies" or "legendary_enemies" => ClassifyEnemy(hay),
                "humans" => ClassifyHuman(hay),
                "aid_food" => ClassifyAidFood(rt, hay),
                "weapons" => ClassifyWeapon(rt, hay),
                "clothes" => ClassifyClothes(rt, hay),
                "junk" => ClassifyJunk(rt, hay),
                "plants" => ClassifyPlant(hay),
                "plans" => ClassifyPlan(hay),
                "notes_holotapes" => ClassifyNoteHolotape(rt, hay),
                "workbenches" => ClassifyWorkbench(hay),
                "camp_storage" => ClassifyCampStorage(hay),
                "events" => ClassifyEvent(rt, hay),
                "magazines" => ClassifyMagazine(hay),
                "vending" => ClassifyVending(hay),
                "bobbleheads" or "loot_bags" => ("", ""),
                _ => ClassifyByRecordType(rt)
            };
        }

        public static List<EspSubsection> Summarize(IEnumerable<EspEntry> entries)
        {
            var counts = new Dictionary<string, (string Label, int Count, int Order)>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                var (id, label) = Classify(e);
                if (string.IsNullOrEmpty(id)) continue;
                if (counts.TryGetValue(id, out var cur))
                    counts[id] = (cur.Label, cur.Count + 1, cur.Order);
                else
                    counts[id] = (label, 1, id == "other" ? 999 : counts.Count);
            }

            // Only show subsections when a category actually splits into 2+ groups.
            if (counts.Count < 2) return new List<EspSubsection>();

            return counts
                .OrderBy(kv => kv.Key == "other" ? 1 : 0)
                .ThenByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Value.Label, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new EspSubsection { Id = kv.Key, Label = kv.Value.Label, Count = kv.Value.Count })
                .ToList();
        }

        private static bool HasAny(string text, params string[] needles)
        {
            foreach (string n in needles)
            {
                if (text.Contains(n, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static (string, string) ClassifyWorldObject(string rt, string hay)
        {
            if (HasAny(hay, "treasuremound", "treasure_mound", "treasure mound", "digspot", "dig_spot", "dig spot", "mound_dig", "dirtmound", "dirt mound", "buriedtreasure", "buried treasure", "moundtreasure"))
                return ("dig_spots", "Treasure / Dig Spots");
            if (rt == "KEYM" || HasAny(hay, "keycard", "passcode", "access card", "id card"))
                return ("keys", "Keys & Keycards");
            if (HasAny(hay, "trap", "tripwire", "mine_", "bear trap", "beartrap", "punji", "flamethrowertrap", "teslaarc", "turret"))
                return ("traps", "Traps & Hazards");
            if (HasAny(hay, "terminal", "computer", "keypad", "button", "switch", "lever", "valve", "intercom"))
                return ("terminals_switches", "Terminals & Switches");
            if (rt == "ACTI")
                return ("activators", "Activators");
            if (rt == "CONT")
                return ("containers", "Containers");
            if (rt == "FURN")
                return ("furniture", "Furniture");
            if (HasAny(hay, "door", "gate", "hatch", "elevator"))
                return ("doors", "Doors & Gates");
            if (rt == "MSTT")
                return ("movable_statics", "Movable Statics");
            if (rt == "STAT")
                return ("statics", "Statics & Props");
            return ("other", "Other");
        }

        private static (string, string) ClassifyLootSpot(string rt, string hay)
        {
            if (HasAny(hay, "mound", "dig", "treasure", "buried"))
                return ("dig_spots", "Treasure / Dig Spots");
            if (HasAny(hay, "safe", "lockbox", "steamer", "trunk", "footlocker", "wall safe", "floor safe"))
                return ("safes", "Safes & Lockboxes");
            if (HasAny(hay, "capstash", "cap stash", "caps stash", "register", "cash"))
                return ("cap_stashes", "Cap Stashes & Registers");
            if (HasAny(hay, "ammo", "medkit", "first aid", "firstaid", "chem", "mirror", "toolbox", "cooler", "duffel", "explosive", "crate", "chest", "cache"))
                return ("caches", "Boxes & Caches");
            if (rt == "ACTI")
                return ("activators", "Activators");
            return ("other", "Other Loot Spots");
        }

        private static (string, string) ClassifyBoss(string hay)
        {
            if (HasAny(hay, "scorchbeast"))
                return ("scorchbeast", "Scorchbeast / Queen");
            if (HasAny(hay, "colossus", "earle", "wendigo"))
                return ("wendigo_colossus", "Wendigo Colossus / Earle");
            if (HasAny(hay, "ultracite titan", "ultracitetitan", "molerattitan", "mole rat titan", "titan"))
                return ("ultracite_titan", "Ultracite Titan");
            if (HasAny(hay, "goliath", "en06", "guardian", "ultracite terror", "ultraciteterror", "snake", "epsilon", "raid"))
                return ("raid_goliaths", "Raid & Storm Goliaths");
            if (HasAny(hay, "imposter", "sheepsquatch"))
                return ("sheepsquatch", "Sheepsquatch / Imposter");
            if (HasAny(hay, "mirelurk"))
                return ("mirelurk_queen", "Mirelurk Queen & Kings");
            if (HasAny(hay, "behemoth", "supermutant", "super mutant"))
                return ("behemoth", "Behemoths & Super Mutants");
            if (HasAny(hay, "deathclaw"))
                return ("deathclaw", "Deathclaws");
            if (HasAny(hay, "grafton"))
                return ("grafton", "Grafton Monster");
            if (HasAny(hay, "mothman", "flatwoods"))
                return ("mothman_flatwoods", "Mothman & Flatwoods");
            if (HasAny(hay, "ogua", "bluedevil", "blue devil", "jersey"))
                return ("blue_devil_ogua", "Blue Devil, Ogua & Cryptids");
            if (HasAny(hay, "robot", "sentry", "assaultron", "protectron", "vertibird", "cargobot", "liberty"))
                return ("boss_robots", "Boss Robots");
            return ("other", "Other Bosses");
        }

        private static (string, string) ClassifyEnemy(string hay)
        {
            if (HasAny(hay, "scorchbeast"))
                return ("scorchbeasts", "Scorchbeasts");
            if (HasAny(hay, "deathclaw"))
                return ("deathclaws", "Deathclaws");
            if (HasAny(hay, "wendigo", "colossus", "earle"))
                return ("wendigos", "Wendigos");
            if (HasAny(hay, "mothman", "sheepsquatch", "flatwoods", "grafton", "snallygaster", "jersey", "ogua", "bluedevil", "blue devil", "titan"))
                return ("cryptids", "Cryptids");
            if (HasAny(hay, "robot", "protectron", "assaultron", "sentry", "gutsy", "handy", "eyebot", "robobrain", "turret", "liberator", "vertibird", "cargobot", "goliath", "en06"))
                return ("robots", "Robots & Turrets");
            if (HasAny(hay, "moleminer", "mole miner"))
                return ("mole_miners", "Mole Miners");
            if (HasAny(hay, "supermutant", "super mutant", "behemoth", "floater"))
                return ("super_mutants", "Super Mutants");
            if (HasAny(hay, "scorched"))
                return ("scorched", "Scorched");
            if (HasAny(hay, "ghoul", "glowing one"))
                return ("ghouls", "Feral Ghouls");
            if (HasAny(hay, "mirelurk", "hermit", "fogcrawler", "fog crawler", "angler", "gulper"))
                return ("mirelurks_aquatic", "Mirelurks & Aquatic");
            if (HasAny(hay, "radscorpion", "bloatfly", "bloodbug", "stingwing", "radroach", "tick", "ant", "honeybeast", "honey beast", "cricket", "firefly", "bee"))
                return ("insects", "Insects & Bugs");
            if (HasAny(hay, "dog", "wolf", "hound", "mutanthound", "mongrel", "fox"))
                return ("canines", "Dogs, Wolves & Hounds");
            if (HasAny(hay, "yaoguai", "yao guai", "radstag", "bear", "megasloth", "mega sloth", "brahmin", "molerat", "mole rat", "radtoad", "beaver", "opossum", "rabbit", "chicken", "frog", "squirrel", "cat", "thrasher", "alien", "overgrown", "trog"))
                return ("wildlife", "Beasts & Wildlife");
            if (HasAny(hay, "raider", "cultist", "bloodeagle", "blood eagle", "communist", "fanatic", "lost", "settler", "human", "enclave", "brotherhood"))
                return ("humanoids", "Raiders, Cultists & Humans");
            return ("other", "Other Enemies");
        }

        private static (string, string) ClassifyHuman(string hay)
        {
            if (HasAny(hay, "bloodeagle", "blood eagle", "raider"))
                return ("raiders", "Raiders & Blood Eagles");
            if (HasAny(hay, "cultist", "mothman"))
                return ("cultists", "Cultists");
            if (HasAny(hay, "communist", "fanatic", "pitt", "atlantic", "overgrown"))
                return ("expedition_comm", "Communists & Expeditions");
            if (HasAny(hay, "moleminer", "mole miner"))
                return ("mole_miners", "Mole Miners");
            if (HasAny(hay, "enclave", "brotherhood", "bos", "responder", "settler", "foundation", "crater"))
                return ("factions", "Factions & Settlers");
            return ("other", "Other Humans");
        }

        private static (string, string) ClassifyAidFood(string rt, string hay)
        {
            if (rt == "AMMO")
                return ("ammo", "Ammo");
            if (HasAny(hay, "stimpak", "radaway", "rad-x", "radx", "med-x", "medx", "buffout", "psycho", "mentats", "overdrive", "fury", "calmex", "daddy-o", "day tripper", "x-cell", "addictol", "antibiotic", "disease cure", "stealth boy", "serum", "formula p", "berry", "grape", "orange mentats", "healing salve", "blood pack", "chem", "antiseptic", "medicine", "vaccine"))
                return ("chems", "Chems & Medicine");
            if (HasAny(hay, "nuka", "water", "beer", "whiskey", "vodka", "rum", "wine", "tea", "coffee", "juice", "milk", "punch", "booze", "cola", "brew", "moonshine", "bourbon", "gin", "ale", "lager", "soda", "drink", "lemonade", "cider", "shine"))
                return ("drinks", "Drinks & Nuka-Cola");
            if (rt == "INGR" || HasAny(hay, "raw ", "meat", "egg", "gland", "sac", "venom", "blood"))
                return ("ingredients", "Raw & Ingredients");
            if (HasAny(hay, "steak", "soup", "stew", "pie", "cake", "cobbler", "roast", "jerky", "dog food", "cram", "sugar bombs", "salisbury", "instamash", "blamco", "mac", "pork", "gum", "candy", "canned", "preserved", "prewar", "cooked", "filet", "burger", "chops", "sweetroll", "donut", "muffin", "bread", "curry", "omelette", "sandwich", "pepperoni", "tato", "corn", "melon", "mutfruit", "carrot", "gourd", "pumpkin", "berry", "cranberry", "razorgrain", "pemmican", "sausage", "ribs", "stew", "biscuit", "cracker", "chips", "popcorn", "honey", "sugar", "spice", "pepper", "salt"))
                return ("food", "Food & Meals");
            return ("other", "Other Aid");
        }

        private static (string, string) ClassifyWeapon(string rt, string hay)
        {
            if (rt == "AMMO") return ("ammo", "Ammo");
            if (rt == "OMOD") return ("mods", "Weapon Mods");
            if (HasAny(hay, "grenade", "mine", "molotov", "dynamite", "tomahawk", "throwing", "floater", "orbital", "nuka quantum grenade"))
                return ("explosives", "Grenades & Mines");
            if (HasAny(hay, "minigun", "gatling", "50 cal", "50cal", "lmg", "light machine", "flamer", "cremator", "auto grenade", "missile", "fat man", "fatman", "broadsider", "harpoon", "pepper shaker", "plasma caster", "incinerator", "cryolator", "hellstorm"))
                return ("heavy", "Heavy Guns");
            if (HasAny(hay, "shotgun", "double barrel", "pump action", "cold shoulder", "gauss shotgun"))
                return ("shotguns", "Shotguns");
            if (HasAny(hay, "bow", "crossbow"))
                return ("bows", "Bows & Crossbows");
            if (HasAny(hay, "pistol", "revolver", "10mm", "44", "alien blaster", "crusader", "gamma gun", "flare gun", "western", "single action", "black powder pistol", "pipe bolt-action pistol"))
                return ("pistols", "Pistols & Revolvers");
            if (HasAny(hay, "rifle", "handmade", "fixer", "railway", "gauss", "lever", "plasma", "laser", "tesla", "enclave", "assault", "hunting", "submachine", "radium", "carbine", "black powder", "dragon", "syringer"))
                return ("rifles", "Rifles & Energy");
            if (HasAny(hay, "sword", "axe", "sledge", "hammer", "knife", "blade", "dagger", "gauntlet", "claw", "fist", "knuckles", "bat", "chainsaw", "auto axe", "ripper", "drill", "spear", "staff", "pole", "machete", "shovel", "wrench", "club", "cane", "baton", "ski", "shishkebab", "tenderizer", "warglaive", "pickaxe", "pitchfork", "board", "hatchet", "rolling pin", "pool cue", "golf", "guitar", "tambourine", "boxing", "meathook", "bear arm"))
                return ("melee", "Melee & Unarmed");
            return ("other", "Other Weapons");
        }

        private static (string, string) ClassifyClothes(string rt, string hay)
        {
            if (HasAny(hay, "mask", "hat", "helmet", "hood", "cap", "beret", "bandana", "glasses", "goggles", "visor", "veil", "crown", "headband", "headwear", "fasnacht"))
                return ("headwear", "Masks & Hats");
            if (HasAny(hay, "backpack", "flair"))
                return ("backpacks", "Backpacks");
            if (HasAny(hay, "power armor", "powerarmor", "pa_", "t-45", "t-51", "t-60", "t-65", "x-01", "excavator", "ultracite", "hellcat", "union", "strangler heart", "vulcan"))
                return ("power_armor", "Power Armor");
            if (HasAny(hay, "underarmor", "under armor", "vault suit", "vault 76", "long johns", "harness", "flannel", "road leathers"))
                return ("underarmor", "Underarmor");
            if (HasAny(hay, "chest", "left arm", "right arm", "left leg", "right leg", "armor", "combat", "marine", "scout", "secret service", "recon", "botsmith", "arctic", "civil engineer", "trapper", "wood", "metal", "leather", "raider"))
                return ("armor", "Armor Pieces");
            if (HasAny(hay, "outfit", "jumpsuit", "dress", "suit", "coat", "jacket", "uniform", "robe", "costume", "asylum", "fatigues", "overalls", "shirt", "pants", "garb", "tuxedo"))
                return ("outfits", "Outfits & Apparel");
            return ("other", "Other Apparel");
        }

        private static (string, string) ClassifyJunk(string rt, string hay)
        {
            if (rt == "CMPO" || HasAny(hay, "bulk ", "scrap", "ore", "flux", "raw ", "refined "))
                return ("scrap_ore", "Scrap, Bulk & Ore");
            if (HasAny(hay, "teddy", "bear", "mr. fuzzy", "mr fuzzy", "giddyup", "toy", "model", "plush", "stein", "gnome", "souvenir", "trophy", "guitar", "accordion", "banjo", "trumpet", "violin", "drum", "chess", "board game"))
                return ("toys_collectibles", "Toys & Collectibles");
            if (HasAny(hay, "circuit", "gear", "spring", "screw", "oil", "nuclear", "battery", "core", "fuse", "chip", "module", "board", "sensor", "camera", "phone", "typewriter", "fan", "clock", "microscope", "globe", "fuel", "canister", "tank", "motor", "coil", "tube", "relay", "radar"))
                return ("tech_industrial", "Tech & Industrial");
            if (HasAny(hay, "bottle", "can", "jar", "tin", "bucket", "pot", "pan", "cup", "mug", "bowl", "plate", "tray", "soap", "broom", "mop", "clipboard", "folder", "bag", "box", "crate", "pillow", "blanket", "towel", "umbrella", "vase"))
                return ("household", "Household");
            return ("other", "Other Junk & Misc");
        }

        private static (string, string) ClassifyPlant(string hay)
        {
            if (HasAny(hay, "flux", "nuked", "blast", "cobalt", "crimson", "fluorescent", "violet", "yellowcake"))
                return ("flux", "Nuked / Raw Flux");
            if (HasAny(hay, "shroom", "mushroom", "fungus", "brain", "firecap", "glowing fungus", "gut shroom"))
                return ("fungi", "Fungi & Mushrooms");
            if (HasAny(hay, "berry", "mutfruit", "cranberry", "blackberry", "starlight", "snaptail", "melon", "gourd", "pumpkin", "tato", "corn", "razorgrain", "carrot", "tarberry"))
                return ("crops_berries", "Berries & Crops");
            if (HasAny(hay, "flower", "blossom", "bloom", "fern", "leaf", "thistle", "soot", "ash rose", "rhododendron", "bloodleaf", "aster", "strangler", "kaleidopore", "pitcher", "fever", "silt", "ginseng", "luria"))
                return ("flowers_herbs", "Flowers & Herbs");
            return ("other", "Other Plants");
        }

        private static (string, string) ClassifyPlan(string hay)
        {
            if (HasAny(hay, "recipe:"))
                return ("recipes", "Recipes & Chems");
            if (HasAny(hay, "power armor", "t-45", "t-51", "t-60", "t-65", "x-01", "ultracite", "excavator", "hellcat", "armor", "helmet", "lining", "jet pack", "calibrated", "shielded", "underarmor"))
                return ("armor_plans", "Armor & Power Armor");
            if (HasAny(hay, "rifle", "gun", "pistol", "shotgun", "revolver", "sword", "axe", "blade", "sledge", "knife", "gauntlet", "receiver", "barrel", "scope", "magazine", "grip", "stock", "muzzle", "grenade", "mine", "bow", "flamer", "gatling", "minigun", "plasma", "laser", "tesla"))
                return ("weapon_plans", "Weapons & Mods");
            if (HasAny(hay, "outfit", "hat", "mask", "costume", "suit", "dress", "backpack", "flair", "hood", "beret", "uniform"))
                return ("apparel_plans", "Outfits & Backpacks");
            if (HasAny(hay, "plushie", "lamp", "light", "bed", "chair", "table", "rug", "sign", "poster", "wall", "floor", "roof", "door", "fence", "statue", "display", "tube", "generator", "turret", "vendor", "stash", "workbench", "bench", "couch", "desk", "shelf", "cabinet", "clock", "curtain", "neon", "letter", "tree", "plant", "taxidermy", "mounted", "stein"))
                return ("camp_plans", "C.A.M.P. & Decor");
            return ("other", "Other Plans");
        }

        private static (string, string) ClassifyNoteHolotape(string rt, string hay)
        {
            if (HasAny(hay, "treasure map", "treasuremap"))
                return ("treasure_maps", "Treasure Maps");
            if (rt == "NOTE" || HasAny(hay, "holotape", "tape", "game", "pip-boy"))
                return ("holotapes", "Holotapes");
            if (HasAny(hay, "letter", "diary", "journal", "log", "memo", "note", "flyer", "manifest", "report", "clue", "code", "password"))
                return ("notes", "Notes & Letters");
            return ("other", "Other");
        }

        private static (string, string) ClassifyWorkbench(string hay)
        {
            if (HasAny(hay, "weapon")) return ("weapons_bench", "Weapons Workbench");
            if (HasAny(hay, "power armor", "powerarmor")) return ("pa_station", "Power Armor Station");
            if (HasAny(hay, "armor")) return ("armor_bench", "Armor Workbench");
            if (HasAny(hay, "chem", "chemistry")) return ("chem_bench", "Chemistry Station");
            if (HasAny(hay, "tinker")) return ("tinker_bench", "Tinker's Workbench");
            if (HasAny(hay, "cook", "stove", "grill", "spit", "campfire")) return ("cooking", "Cooking Stations");
            if (HasAny(hay, "brew", "ferment")) return ("brewing", "Brewing & Fermenter");
            return ("other", "Other Workbenches");
        }

        private static (string, string) ClassifyCampStorage(string hay)
        {
            if (HasAny(hay, "scrapbox", "scrap box", "ammo", "aid box"))
                return ("scrap_ammo", "Scrap & Ammo Boxes");
            if (HasAny(hay, "display", "case", "rack", "mannequin", "fridge", "freezer", "cooler", "cryo"))
                return ("displays_fridges", "Displays & Freezers");
            if (HasAny(hay, "stash"))
                return ("stash", "Stash Boxes");
            return ("other", "Other Storage");
        }

        private static (string, string) ClassifyEvent(string rt, string hay)
        {
            if (rt == "NPC_") return ("event_npcs", "Creatures & NPCs");
            if (rt == "ACTI") return ("event_activators", "Activators & Objectives");
            if (rt == "CONT") return ("event_containers", "Containers & Rewards");
            if (rt == "MISC" || rt == "KEYM") return ("event_items", "Event Items");
            return ("other", "Other Event Objects");
        }

        private static (string, string) ClassifyMagazine(string hay)
        {
            if (HasAny(hay, "live & love", "live and love")) return ("live_love", "Live & Love");
            if (HasAny(hay, "guns and bullets", "guns & bullets")) return ("guns_bullets", "Guns and Bullets");
            if (HasAny(hay, "backwoodsman")) return ("backwoodsman", "Backwoodsman");
            if (HasAny(hay, "grognak")) return ("grognak", "Grognak the Barbarian");
            if (HasAny(hay, "astoundingly awesome")) return ("astoundingly", "Astoundingly Awesome");
            if (HasAny(hay, "tesla science")) return ("tesla", "Tesla Science");
            if (HasAny(hay, "scouts' life", "scouts life")) return ("scouts", "Scouts' Life");
            if (HasAny(hay, "tumblers today")) return ("tumblers", "Tumblers Today");
            if (HasAny(hay, "covert operations")) return ("covert", "U.S. Covert Ops");
            if (HasAny(hay, "unstoppables")) return ("unstoppables", "Unstoppables");
            return ("other", "Other Magazines");
        }

        private static (string, string) ClassifyBobblehead(string hay)
        {
            if (HasAny(hay, "strength", "perception", "endurance", "charisma", "intelligence", "agility", "luck"))
                return ("special", "S.P.E.C.I.A.L.");
            if (HasAny(hay, "leader", "glowing"))
                return ("leader_glowing", "Leader & Glowing");
            return ("skills_combat", "Skills & Combat");
        }

        private static (string, string) ClassifyVending(string hay)
        {
            if (HasAny(hay, "player", "camp", "register", "trench", "sells")) return ("player_vendors", "Player Vendors");
            if (HasAny(hay, "scrip", "legendary", "purveyor", "gold", "bullion", "ammo")) return ("exchange", "Exchange Machines");
            if (HasAny(hay, "nuka", "milk", "ice", "eat-o-tronic", "medical", "med")) return ("world_vending", "World Vending");
            return ("other", "Other Vending");
        }

        private static (string, string) ClassifyByRecordType(string rt) => rt switch
        {
            "ACTI" => ("activators", "Activators"),
            "KEYM" => ("keys", "Keys"),
            "CONT" => ("containers", "Containers"),
            "FURN" => ("furniture", "Furniture"),
            "MISC" => ("misc", "Misc"),
            "ALCH" => ("aid", "Aid"),
            "WEAP" => ("weapons", "Weapons"),
            "ARMO" => ("armor", "Armor"),
            "BOOK" => ("books", "Books"),
            "NOTE" => ("notes", "Notes"),
            "STAT" => ("statics", "Statics"),
            "MSTT" => ("movable_statics", "Movable Statics"),
            "NPC_" => ("npcs", "NPCs"),
            _ => ("other", "Other")
        };
    }
}
