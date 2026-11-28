using System;
using System.Collections.Generic;
using System.Text;

namespace F76ManagerApp.Managers
{
    public static partial class SwfPreview
    {
        private sealed class AbcFile
        {
            public int Major, Minor;
            public readonly List<int> Ints = new() { 0 };
            public readonly List<uint> Uints = new() { 0 };
            public readonly List<double> Doubles = new() { 0 };
            public readonly List<string> Strings = new() { "" };
            public readonly List<AbcNamespace> Namespaces = new() { new() };
            public readonly List<AbcNsSet> NsSets = new() { new() };
            public readonly List<AbcMultiname> Multinames = new() { new() };
            public readonly List<AbcMethod> Methods = new();
            public readonly List<AbcMetadata> Metadata = new();
            public readonly List<AbcInstance> Instances = new();
            public readonly List<AbcClass> Classes = new();
            public readonly List<AbcScript> Scripts = new();
            public readonly List<AbcMethodBody> Bodies = new();
        }

        private sealed class AbcNamespace
        {
            public int Kind;
            public int NameIndex;
        }

        private sealed class AbcNsSet
        {
            public List<int> Ns = new();
        }

        private sealed class AbcMultiname
        {
            public int Kind;
            public int NameIndex;
            public int NsIndex;
            public int NsSetIndex;
            public int QNameIndex;
            public List<int> Types = new();
        }

        private sealed class AbcMethod
        {
            public int NameIndex;
            public int ReturnType;
            public List<int> ParamTypes = new();
            public List<int> ParamNames = new();
            public int Flags;
            public List<(int Value, int Kind)> Options = new();
        }

        private sealed class AbcMetadata
        {
            public int NameIndex;
            public List<(int Key, int Value)> Items = new();
        }

        private sealed class AbcTrait
        {
            public int NameIndex;
            public int Kind;
            public int Attr;
            public int SlotId;
            public int TypeName;
            public int VIndex;
            public int VKind;
            public int MethodIndex;
            public int ClassIndex;
            public int FunctionIndex;
            public List<int> Metadata = new();
        }

        private sealed class AbcInstance
        {
            public int NameIndex;
            public int SuperIndex;
            public int Flags;
            public int ProtectedNs;
            public List<int> Interfaces = new();
            public int Iinit;
            public List<AbcTrait> Traits = new();
        }

        private sealed class AbcClass
        {
            public int Cinit;
            public List<AbcTrait> Traits = new();
        }

        private sealed class AbcScript
        {
            public int Init;
            public List<AbcTrait> Traits = new();
        }

        private sealed class AbcMethodBody
        {
            public int Method;
            public int MaxStack;
            public int LocalCount;
            public int InitScopeDepth;
            public int MaxScopeDepth;
            public byte[] Code = Array.Empty<byte>();
            public List<(int From, int To, int Target, int ExcType, int VarName)> Exceptions = new();
            public List<AbcTrait> Traits = new();
        }

        private static List<ScriptInfo> DecompileAbc(byte[] abcData, Action<string>? log)
        {
            var result = new List<ScriptInfo>();
            AbcFile abc;
            try
            {
                abc = ParseAbc(abcData);
            }
            catch (Exception ex)
            {
                log?.Invoke($"[SWF] ABC parse failed: {ex.Message}");
                result.Add(new ScriptInfo { Name = "ABC (raw)", Text = $"/* ABC parse failed: {ex.Message} */" });
                return result;
            }

            var bodyByMethod = new Dictionary<int, AbcMethodBody>();
            foreach (AbcMethodBody body in abc.Bodies)
                bodyByMethod[body.Method] = body;

            for (int i = 0; i < abc.Instances.Count; i++)
            {
                AbcInstance inst = abc.Instances[i];
                AbcClass cls = i < abc.Classes.Count ? abc.Classes[i] : new AbcClass();
                string className = MultinameToString(abc, inst.NameIndex);
                if (string.IsNullOrWhiteSpace(className)) className = $"Class{i}";

                var sb = new StringBuilder();
                string super = MultinameToString(abc, inst.SuperIndex);
                bool isInterface = (inst.Flags & 0x04) != 0;
                bool isFinal = (inst.Flags & 0x02) != 0;
                bool isDynamic = (inst.Flags & 0x01) == 0;
                bool isNs = (inst.Flags & 0x08) != 0;
                _ = isNs;

                if (isFinal) sb.Append("final ");
                if (isDynamic && !isInterface) sb.Append("dynamic ");
                sb.Append(isInterface ? "interface " : "class ");
                sb.Append(className);
                if (!string.IsNullOrEmpty(super) && super != "Object")
                    sb.Append(" extends ").Append(super);
                if (inst.Interfaces.Count > 0)
                {
                    sb.Append(isInterface ? " extends " : " implements ");
                    for (int n = 0; n < inst.Interfaces.Count; n++)
                    {
                        if (n > 0) sb.Append(", ");
                        sb.Append(MultinameToString(abc, inst.Interfaces[n]));
                    }
                }
                sb.AppendLine(" {");

                foreach (AbcTrait trait in cls.Traits)
                    AppendTrait(sb, abc, trait, bodyByMethod, isStatic: true);

                foreach (AbcTrait trait in inst.Traits)
                    AppendTrait(sb, abc, trait, bodyByMethod, isStatic: false);

                // constructor
                if (!isInterface)
                {
                    sb.Append("    public function ").Append(SimpleName(className)).Append("()");
                    if (bodyByMethod.TryGetValue(inst.Iinit, out AbcMethodBody? ctorBody))
                    {
                        sb.AppendLine(" {");
                        AppendMethodBody(sb, abc, inst.Iinit, ctorBody, "        ");
                        sb.AppendLine("    }");
                    }
                    else sb.AppendLine(" {}");
                }

                // static initializer as comment if present
                if (bodyByMethod.TryGetValue(cls.Cinit, out AbcMethodBody? cinit) && cinit.Code.Length > 0)
                {
                    sb.AppendLine("    // static initializer");
                    sb.AppendLine("    // {");
                    AppendMethodBody(sb, abc, cls.Cinit, cinit, "    //     ");
                    sb.AppendLine("    // }");
                }

                sb.AppendLine("}");
                result.Add(new ScriptInfo { Name = className, Text = sb.ToString() });
            }

            // Script-level traits (package code)
            for (int s = 0; s < abc.Scripts.Count; s++)
            {
                AbcScript script = abc.Scripts[s];
                if (script.Traits.Count == 0 && !bodyByMethod.ContainsKey(script.Init))
                    continue;
                var sb = new StringBuilder();
                sb.AppendLine($"// script {s}");
                foreach (AbcTrait trait in script.Traits)
                {
                    int kind = trait.Kind & 0x0F;
                    if (kind == 4) continue; // Class traits already emitted
                    AppendTrait(sb, abc, trait, bodyByMethod, isStatic: false);
                }
                if (bodyByMethod.TryGetValue(script.Init, out AbcMethodBody? initBody) && initBody.Code.Length > 0)
                {
                    sb.AppendLine("// script init");
                    AppendMethodBody(sb, abc, script.Init, initBody, "");
                }
                string text = sb.ToString().Trim();
                if (text.Length > 0)
                    result.Add(new ScriptInfo { Name = $"Script {s}", Text = text });
            }

            if (result.Count == 0)
            {
                result.Add(new ScriptInfo
                {
                    Name = "ABC",
                    Text = $"/* {abc.Methods.Count} methods, {abc.Instances.Count} classes, no decompilable scripts */"
                });
            }
            return result;
        }

        /// <summary>
        /// Put game/HUD classes first; demote embedded fonts; label Flash/Scaleform shared libraries.
        /// </summary>
        private static void OrderScripts(List<ScriptInfo> scripts, IEnumerable<string> symbolNames)
        {
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in symbolNames)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                symbols.Add(name.Trim());
                int dot = name.LastIndexOf('.');
                if (dot >= 0 && dot < name.Length - 1)
                    symbols.Add(name[(dot + 1)..]);
            }

            static bool IsLibrary(string name)
            {
                return name.StartsWith("fl.", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("com.adobe.", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("scaleform.", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Shared.AS3", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("Shared.GlobalFunc", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Mobile.", StringComparison.OrdinalIgnoreCase);
            }

            static bool IsFont(ScriptInfo s)
            {
                string name = s.Name ?? "";
                if (name.StartsWith('$') || name.Contains(".$", StringComparison.Ordinal))
                    return true;
                string text = s.Text ?? "";
                return text.Contains("extends flash.text.Font", StringComparison.Ordinal);
            }

            static bool MatchesSymbol(string name, HashSet<string> symbols)
            {
                if (symbols.Contains(name)) return true;
                int dot = name.LastIndexOf('.');
                if (dot >= 0 && symbols.Contains(name[(dot + 1)..])) return true;
                foreach (string sym in symbols)
                {
                    if (name.EndsWith("." + sym, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }

            // 0 symbol-linked game, 1 other game, 2 libraries, 3 fonts, 4 anonymous scripts
            int Rank(ScriptInfo s)
            {
                if (IsFont(s)) return 3;
                if (MatchesSymbol(s.Name, symbols)) return 0;
                if (IsLibrary(s.Name)) return 2;
                if (s.Name.StartsWith("Script ", StringComparison.Ordinal)) return 4;
                return 1;
            }

            scripts.Sort((a, b) =>
            {
                int cmp = Rank(a).CompareTo(Rank(b));
                if (cmp != 0) return cmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            for (int i = 0; i < scripts.Count; i++)
            {
                if (!IsLibrary(scripts[i].Name)) continue;
                if (scripts[i].Name.StartsWith("Library / ", StringComparison.Ordinal)) continue;
                scripts[i] = new ScriptInfo
                {
                    Name = "Library / " + scripts[i].Name,
                    Text = scripts[i].Text
                };
            }
        }

        private static void AppendTrait(StringBuilder sb, AbcFile abc, AbcTrait trait,
            Dictionary<int, AbcMethodBody> bodies, bool isStatic)
        {
            int kind = trait.Kind & 0x0F;
            string name = MultinameToString(abc, trait.NameIndex);
            string mods = TraitMods(trait, isStatic);

            switch (kind)
            {
                case 0: // Slot
                case 6: // Const
                    {
                        string kw = kind == 6 ? "const" : "var";
                        string type = MultinameToString(abc, trait.TypeName);
                        sb.Append("    ").Append(mods).Append(kw).Append(' ').Append(name);
                        if (!string.IsNullOrEmpty(type)) sb.Append(':').Append(type);
                        if (trait.VIndex != 0)
                            sb.Append(" = ").Append(ConstantToString(abc, trait.VKind, trait.VIndex));
                        sb.AppendLine(";");
                        break;
                    }
                case 1: // Method
                case 2: // Getter
                case 3: // Setter
                    {
                        string prefix = kind == 2 ? "get " : kind == 3 ? "set " : "";
                        AbcMethod? method = trait.MethodIndex >= 0 && trait.MethodIndex < abc.Methods.Count
                            ? abc.Methods[trait.MethodIndex] : null;
                        sb.Append("    ").Append(mods).Append("function ").Append(prefix).Append(name);
                        sb.Append('(');
                        if (method != null)
                        {
                            for (int i = 0; i < method.ParamTypes.Count; i++)
                            {
                                if (i > 0) sb.Append(", ");
                                string pname = i < method.ParamNames.Count && method.ParamNames[i] > 0
                                    ? StringAt(abc, method.ParamNames[i])
                                    : $"arg{i}";
                                string ptype = MultinameToString(abc, method.ParamTypes[i]);
                                sb.Append(pname);
                                if (!string.IsNullOrEmpty(ptype)) sb.Append(':').Append(ptype);
                            }
                            if ((method.Flags & 0x04) != 0) // NEED_REST
                            {
                                if (method.ParamTypes.Count > 0) sb.Append(", ");
                                sb.Append("...rest");
                            }
                        }
                        sb.Append(')');
                        if (method != null)
                        {
                            string ret = MultinameToString(abc, method.ReturnType);
                            if (!string.IsNullOrEmpty(ret) && kind != 3) sb.Append(':').Append(ret);
                        }
                        if (bodies.TryGetValue(trait.MethodIndex, out AbcMethodBody? body))
                        {
                            sb.AppendLine(" {");
                            AppendMethodBody(sb, abc, trait.MethodIndex, body, "        ");
                            sb.AppendLine("    }");
                        }
                        else sb.AppendLine(";");
                        break;
                    }
                case 4: // Class
                    break;
                case 5: // Function
                    {
                        sb.Append("    ").Append(mods).Append("function ").Append(name).Append("()");
                        if (bodies.TryGetValue(trait.FunctionIndex, out AbcMethodBody? body))
                        {
                            sb.AppendLine(" {");
                            AppendMethodBody(sb, abc, trait.FunctionIndex, body, "        ");
                            sb.AppendLine("    }");
                        }
                        else sb.AppendLine(";");
                        break;
                    }
            }
        }

        private static string TraitMods(AbcTrait trait, bool isStatic)
        {
            var sb = new StringBuilder("public ");
            if ((trait.Attr & 0x02) != 0) sb.Append("override ");
            if ((trait.Attr & 0x01) != 0) sb.Append("final ");
            if (isStatic) sb.Append("static ");
            return sb.ToString();
        }

        private static string SimpleName(string qname)
        {
            int idx = qname.LastIndexOf('.');
            return idx >= 0 ? qname[(idx + 1)..] : qname;
        }

        private static string StringAt(AbcFile abc, int index)
        {
            if (index < 0 || index >= abc.Strings.Count) return "";
            return abc.Strings[index];
        }

        private static string MultinameToString(AbcFile abc, int index)
        {
            if (index <= 0 || index >= abc.Multinames.Count) return "";
            AbcMultiname mn = abc.Multinames[index];
            return mn.Kind switch
            {
                0x07 or 0x0D => Qualify(abc, mn.NsIndex, mn.NameIndex), // QName / QNameA
                0x0F or 0x10 => StringAt(abc, mn.NameIndex), // RTQName
                0x11 or 0x12 => "*", // RTQNameL
                0x09 or 0x0E => StringAt(abc, mn.NameIndex), // Multiname
                0x1B or 0x1C => "*", // MultinameL
                0x1D => TypeName(abc, mn), // Generic
                _ => StringAt(abc, mn.NameIndex)
            };
        }

        private static string TypeName(AbcFile abc, AbcMultiname mn)
        {
            string baseName = MultinameToString(abc, mn.QNameIndex);
            if (mn.Types.Count == 0) return baseName;
            var sb = new StringBuilder(baseName).Append(".<");
            for (int i = 0; i < mn.Types.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(MultinameToString(abc, mn.Types[i]));
            }
            return sb.Append('>').ToString();
        }

        private static string Qualify(AbcFile abc, int nsIndex, int nameIndex)
        {
            string name = StringAt(abc, nameIndex);
            if (nsIndex <= 0 || nsIndex >= abc.Namespaces.Count) return name;
            string ns = StringAt(abc, abc.Namespaces[nsIndex].NameIndex);
            if (string.IsNullOrEmpty(ns)) return name;
            return ns + "." + name;
        }

        private static string ConstantToString(AbcFile abc, int kind, int index)
        {
            return kind switch
            {
                0x03 => index >= 0 && index < abc.Ints.Count ? abc.Ints[index].ToString() : "0",
                0x04 => index >= 0 && index < abc.Uints.Count ? abc.Uints[index].ToString() : "0",
                0x06 => index >= 0 && index < abc.Doubles.Count
                    ? abc.Doubles[index].ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "0",
                0x01 => index >= 0 && index < abc.Strings.Count
                    ? "\"" + Escape(abc.Strings[index]) + "\""
                    : "\"\"",
                0x0B => "true",
                0x0A => "false",
                0x0C => "null",
                0x00 => "undefined",
                0x08 or 0x16 or 0x17 or 0x18 or 0x19 or 0x1A =>
                    index > 0 && index < abc.Namespaces.Count
                        ? "\"" + Escape(StringAt(abc, abc.Namespaces[index].NameIndex)) + "\""
                        : "null",
                _ => "null"
            };
        }

        private static string Escape(string s) =>
            s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);

        private static AbcFile ParseAbc(byte[] data)
        {
            var r = new AbcReader(data);
            var abc = new AbcFile
            {
                Minor = r.ReadU16(),
                Major = r.ReadU16()
            };

            // ints
            int n = r.ReadU30();
            for (int i = 1; i < n; i++) abc.Ints.Add(r.ReadS32());
            n = r.ReadU30();
            for (int i = 1; i < n; i++) abc.Uints.Add(r.ReadU32());
            n = r.ReadU30();
            for (int i = 1; i < n; i++) abc.Doubles.Add(r.ReadDouble());
            n = r.ReadU30();
            for (int i = 1; i < n; i++) abc.Strings.Add(r.ReadString());
            n = r.ReadU30();
            for (int i = 1; i < n; i++)
                abc.Namespaces.Add(new AbcNamespace { Kind = r.ReadU8(), NameIndex = r.ReadU30() });
            n = r.ReadU30();
            for (int i = 1; i < n; i++)
            {
                var set = new AbcNsSet();
                int count = r.ReadU30();
                for (int j = 0; j < count; j++) set.Ns.Add(r.ReadU30());
                abc.NsSets.Add(set);
            }
            n = r.ReadU30();
            for (int i = 1; i < n; i++)
                abc.Multinames.Add(ReadMultiname(r));

            int methodCount = r.ReadU30();
            for (int i = 0; i < methodCount; i++)
            {
                var m = new AbcMethod();
                int pcount = r.ReadU30();
                m.ReturnType = r.ReadU30();
                for (int p = 0; p < pcount; p++) m.ParamTypes.Add(r.ReadU30());
                m.NameIndex = r.ReadU30();
                m.Flags = r.ReadU8();
                if ((m.Flags & 0x08) != 0) // HAS_OPTIONAL
                {
                    int opt = r.ReadU30();
                    for (int o = 0; o < opt; o++)
                        m.Options.Add((r.ReadU30(), r.ReadU8()));
                }
                if ((m.Flags & 0x80) != 0) // HAS_PARAM_NAMES
                {
                    for (int p = 0; p < pcount; p++) m.ParamNames.Add(r.ReadU30());
                }
                abc.Methods.Add(m);
            }

            int metaCount = r.ReadU30();
            for (int i = 0; i < metaCount; i++)
            {
                var md = new AbcMetadata { NameIndex = r.ReadU30() };
                int itemCount = r.ReadU30();
                for (int j = 0; j < itemCount; j++)
                    md.Items.Add((r.ReadU30(), r.ReadU30()));
                abc.Metadata.Add(md);
            }

            int classCount = r.ReadU30();
            for (int i = 0; i < classCount; i++)
            {
                var inst = new AbcInstance
                {
                    NameIndex = r.ReadU30(),
                    SuperIndex = r.ReadU30(),
                    Flags = r.ReadU8()
                };
                if ((inst.Flags & 0x08) != 0) inst.ProtectedNs = r.ReadU30();
                int iface = r.ReadU30();
                for (int j = 0; j < iface; j++) inst.Interfaces.Add(r.ReadU30());
                inst.Iinit = r.ReadU30();
                ReadTraits(r, inst.Traits);
                abc.Instances.Add(inst);
            }
            for (int i = 0; i < classCount; i++)
            {
                var cls = new AbcClass { Cinit = r.ReadU30() };
                ReadTraits(r, cls.Traits);
                abc.Classes.Add(cls);
            }

            int scriptCount = r.ReadU30();
            for (int i = 0; i < scriptCount; i++)
            {
                var script = new AbcScript { Init = r.ReadU30() };
                ReadTraits(r, script.Traits);
                abc.Scripts.Add(script);
            }

            int bodyCount = r.ReadU30();
            for (int i = 0; i < bodyCount; i++)
            {
                var body = new AbcMethodBody
                {
                    Method = r.ReadU30(),
                    MaxStack = r.ReadU30(),
                    LocalCount = r.ReadU30(),
                    InitScopeDepth = r.ReadU30(),
                    MaxScopeDepth = r.ReadU30()
                };
                int codeLen = r.ReadU30();
                body.Code = r.ReadBytes(codeLen);
                int exCount = r.ReadU30();
                for (int e = 0; e < exCount; e++)
                {
                    body.Exceptions.Add((r.ReadU30(), r.ReadU30(), r.ReadU30(), r.ReadU30(), r.ReadU30()));
                }
                ReadTraits(r, body.Traits);
                abc.Bodies.Add(body);
            }

            return abc;
        }

        private static AbcMultiname ReadMultiname(AbcReader r)
        {
            var mn = new AbcMultiname { Kind = r.ReadU8() };
            switch (mn.Kind)
            {
                case 0x07:
                case 0x0D:
                    mn.NsIndex = r.ReadU30();
                    mn.NameIndex = r.ReadU30();
                    break;
                case 0x0F:
                case 0x10:
                    mn.NameIndex = r.ReadU30();
                    break;
                case 0x11:
                case 0x12:
                    break;
                case 0x09:
                case 0x0E:
                    mn.NameIndex = r.ReadU30();
                    mn.NsSetIndex = r.ReadU30();
                    break;
                case 0x1B:
                case 0x1C:
                    mn.NsSetIndex = r.ReadU30();
                    break;
                case 0x1D:
                    mn.QNameIndex = r.ReadU30();
                    int count = r.ReadU30();
                    for (int i = 0; i < count; i++) mn.Types.Add(r.ReadU30());
                    break;
            }
            return mn;
        }

        private static void ReadTraits(AbcReader r, List<AbcTrait> traits)
        {
            int count = r.ReadU30();
            for (int i = 0; i < count; i++)
            {
                var t = new AbcTrait
                {
                    NameIndex = r.ReadU30()
                };
                int kindByte = r.ReadU8();
                t.Kind = kindByte & 0x0F;
                t.Attr = kindByte >> 4;
                switch (t.Kind)
                {
                    case 0:
                    case 6:
                        t.SlotId = r.ReadU30();
                        t.TypeName = r.ReadU30();
                        t.VIndex = r.ReadU30();
                        if (t.VIndex != 0) t.VKind = r.ReadU8();
                        break;
                    case 1:
                    case 2:
                    case 3:
                        t.SlotId = r.ReadU30();
                        t.MethodIndex = r.ReadU30();
                        break;
                    case 4:
                        t.SlotId = r.ReadU30();
                        t.ClassIndex = r.ReadU30();
                        break;
                    case 5:
                        t.SlotId = r.ReadU30();
                        t.FunctionIndex = r.ReadU30();
                        break;
                }
                if ((t.Attr & 0x04) != 0) // metadata
                {
                    int md = r.ReadU30();
                    for (int m = 0; m < md; m++) t.Metadata.Add(r.ReadU30());
                }
                traits.Add(t);
            }
        }

        private sealed class AbcReader
        {
            private readonly byte[] _data;
            private int _pos;

            public AbcReader(byte[] data) { _data = data; }

            public int ReadU8() => _pos < _data.Length ? _data[_pos++] : 0;

            public int ReadU16()
            {
                int v = ReadU8() | (ReadU8() << 8);
                return v;
            }

            public int ReadU30()
            {
                uint result = 0;
                for (int i = 0; i < 5; i++)
                {
                    uint b = (uint)ReadU8();
                    result |= (b & 0x7Fu) << (7 * i);
                    if ((b & 0x80) == 0) break;
                }
                return (int)(result & 0x3FFFFFFF);
            }

            public int ReadS32()
            {
                int result = 0;
                int shift = 0;
                for (int i = 0; i < 5; i++)
                {
                    int b = ReadU8();
                    result |= (b & 0x7F) << shift;
                    shift += 7;
                    if ((b & 0x80) == 0)
                    {
                        if (shift < 32 && (b & 0x40) != 0)
                            result |= -1 << shift;
                        break;
                    }
                }
                return result;
            }

            public uint ReadU32()
            {
                uint result = 0;
                for (int i = 0; i < 5; i++)
                {
                    uint b = (uint)ReadU8();
                    result |= (b & 0x7Fu) << (7 * i);
                    if ((b & 0x80) == 0) break;
                }
                return result;
            }

            public double ReadDouble()
            {
                if (_pos + 8 > _data.Length) return 0;
                double v = BitConverter.ToDouble(_data, _pos);
                _pos += 8;
                return v;
            }

            public string ReadString()
            {
                int len = ReadU30();
                if (len <= 0 || _pos + len > _data.Length) return "";
                string s = Encoding.UTF8.GetString(_data, _pos, len);
                _pos += len;
                return s;
            }

            public byte[] ReadBytes(int count)
            {
                count = Math.Min(count, Math.Max(0, _data.Length - _pos));
                var buf = new byte[count];
                Buffer.BlockCopy(_data, _pos, buf, 0, count);
                _pos += count;
                return buf;
            }
        }
    }
}
