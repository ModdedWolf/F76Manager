using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace F76ManagerApp.Managers
{
    public static partial class SwfPreview
    {
        private static void AppendMethodBody(StringBuilder sb, AbcFile abc, int methodIndex, AbcMethodBody body, string indent)
        {
            try
            {
                string decompiled = TryDecompileMethod(abc, body);
                if (!string.IsNullOrWhiteSpace(decompiled))
                {
                    foreach (string line in decompiled.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                        sb.Append(indent).AppendLine(line);
                    return;
                }
            }
            catch
            {
                // fall through to bytecode
            }

            sb.Append(indent).AppendLine("/* bytecode */");
            foreach (string line in DisassembleAvm2(abc, body.Code))
                sb.Append(indent).AppendLine(line);
        }

        private static string TryDecompileMethod(AbcFile abc, AbcMethodBody body)
        {
            var stack = new Stack<string>();
            var lines = new List<string>();
            var locals = new string[Math.Max(body.LocalCount, 1)];
            locals[0] = "this";
            for (int i = 1; i < locals.Length; i++) locals[i] = $"local{i}";

            byte[] code = body.Code;
            int pos = 0;
            int guard = 0;
            const int maxOps = 8000;

            while (pos < code.Length && guard++ < maxOps)
            {
                int op = code[pos++];
                switch (op)
                {
                    case 0x20: // pushnull
                        stack.Push("null"); break;
                    case 0x21: // pushundefined
                        stack.Push("undefined"); break;
                    case 0x24: // pushbyte
                        stack.Push(((sbyte)ReadU8(code, ref pos)).ToString(CultureInfo.InvariantCulture)); break;
                    case 0x25: // pushshort
                        stack.Push(ReadS24(code, ref pos).ToString(CultureInfo.InvariantCulture)); break;
                    case 0x26: // pushtrue
                        stack.Push("true"); break;
                    case 0x27: // pushfalse
                        stack.Push("false"); break;
                    case 0x28: // pushnan
                        stack.Push("NaN"); break;
                    case 0x29: // pop
                        if (stack.Count > 0)
                        {
                            string v = stack.Pop();
                            if (!IsSimple(v)) lines.Add(v + ";");
                        }
                        break;
                    case 0x2A: // dup
                        if (stack.Count > 0) stack.Push(stack.Peek());
                        break;
                    case 0x2B: // swap
                        if (stack.Count >= 2)
                        {
                            string a = stack.Pop();
                            string b = stack.Pop();
                            stack.Push(a);
                            stack.Push(b);
                        }
                        break;
                    case 0x2C: // pushstring
                        {
                            int idx = ReadU30(code, ref pos);
                            stack.Push("\"" + Escape(StringAt(abc, idx)) + "\"");
                            break;
                        }
                    case 0x2D: // pushint
                        {
                            int idx = ReadU30(code, ref pos);
                            stack.Push(idx < abc.Ints.Count ? abc.Ints[idx].ToString(CultureInfo.InvariantCulture) : "0");
                            break;
                        }
                    case 0x2E: // pushuint
                        {
                            int idx = ReadU30(code, ref pos);
                            stack.Push(idx < abc.Uints.Count ? abc.Uints[idx].ToString(CultureInfo.InvariantCulture) : "0");
                            break;
                        }
                    case 0x2F: // pushdouble
                        {
                            int idx = ReadU30(code, ref pos);
                            stack.Push(idx < abc.Doubles.Count
                                ? abc.Doubles[idx].ToString(CultureInfo.InvariantCulture)
                                : "0");
                            break;
                        }
                    case 0x30: // pushscope
                        if (stack.Count > 0) stack.Pop();
                        break;
                    case 0x1D: // popscope
                        break;
                    case 0x32: // pushwith
                        if (stack.Count > 0) stack.Pop();
                        break;
                    case 0x40: // newfunction
                        {
                            int mid = ReadU30(code, ref pos);
                            stack.Push($"function#{mid}");
                            break;
                        }
                    case 0x41: // call
                        {
                            int argc = ReadU30(code, ref pos);
                            var args = PopArgs(stack, argc);
                            string receiver = Pop(stack);
                            string func = Pop(stack);
                            stack.Push($"{func}({args}) /* on {receiver} */");
                            break;
                        }
                    case 0x46: // callproperty
                    case 0x4F: // callpropvoid
                    case 0x4A: // constructprop
                        {
                            int mn = ReadU30(code, ref pos);
                            int argc = ReadU30(code, ref pos);
                            var args = PopArgs(stack, argc);
                            string obj = Pop(stack);
                            string name = MultinameToString(abc, mn);
                            string expr = op == 0x4A
                                ? $"new {obj}.{name}({args})"
                                : $"{obj}.{name}({args})";
                            if (op == 0x4F) lines.Add(expr + ";");
                            else stack.Push(expr);
                            break;
                        }
                    case 0x49: // constructsuper
                        {
                            int argc = ReadU30(code, ref pos);
                            var args = PopArgs(stack, argc);
                            Pop(stack); // object
                            lines.Add($"super({args});");
                            break;
                        }
                    case 0x42: // construct
                        {
                            int argc = ReadU30(code, ref pos);
                            var args = PopArgs(stack, argc);
                            string obj = Pop(stack);
                            stack.Push($"new {obj}({args})");
                            break;
                        }
                    case 0x55: // newobject
                        {
                            int count = ReadU30(code, ref pos);
                            var parts = new List<string>();
                            for (int i = 0; i < count; i++)
                            {
                                string val = Pop(stack);
                                string key = Pop(stack);
                                parts.Add($"{key}: {val}");
                            }
                            parts.Reverse();
                            stack.Push("{ " + string.Join(", ", parts) + " }");
                            break;
                        }
                    case 0x56: // newarray
                        {
                            int count = ReadU30(code, ref pos);
                            var parts = PopArgsList(stack, count);
                            stack.Push("[" + string.Join(", ", parts) + "]");
                            break;
                        }
                    case 0x58: // newclass
                        {
                            int idx = ReadU30(code, ref pos);
                            string bas = Pop(stack);
                            string name = idx < abc.Instances.Count
                                ? MultinameToString(abc, abc.Instances[idx].NameIndex)
                                : $"Class{idx}";
                            stack.Push(name);
                            _ = bas;
                            break;
                        }
                    case 0x5D: // findpropstrict
                    case 0x5E: // findproperty
                        {
                            int mn = ReadU30(code, ref pos);
                            stack.Push(MultinameToString(abc, mn));
                            break;
                        }
                    case 0x5F: // finddef
                        {
                            int mn = ReadU30(code, ref pos);
                            stack.Push(MultinameToString(abc, mn));
                            break;
                        }
                    case 0x60: // getlex
                        {
                            int mn = ReadU30(code, ref pos);
                            stack.Push(MultinameToString(abc, mn));
                            break;
                        }
                    case 0x61: // setproperty
                    case 0x68: // initproperty
                        {
                            int mn = ReadU30(code, ref pos);
                            string value = Pop(stack);
                            string obj = Pop(stack);
                            string name = MultinameToString(abc, mn);
                            lines.Add($"{obj}.{name} = {value};");
                            break;
                        }
                    case 0x62: // getlocal
                        {
                            int idx = ReadU30(code, ref pos);
                            stack.Push(Local(locals, idx));
                            break;
                        }
                    case 0x63: // setlocal
                        {
                            int idx = ReadU30(code, ref pos);
                            string value = Pop(stack);
                            lines.Add($"{Local(locals, idx)} = {value};");
                            break;
                        }
                    case 0x64: // getglobalscope
                        stack.Push("global"); break;
                    case 0x65: // getscopeobject
                        {
                            int idx = ReadU8(code, ref pos);
                            stack.Push(idx == 0 ? "this" : $"scope{idx}");
                            break;
                        }
                    case 0x66: // getproperty
                        {
                            int mn = ReadU30(code, ref pos);
                            string obj = Pop(stack);
                            string name = MultinameToString(abc, mn);
                            stack.Push($"{obj}.{name}");
                            break;
                        }
                    case 0x6A: // deleteproperty
                        {
                            int mn = ReadU30(code, ref pos);
                            string obj = Pop(stack);
                            string name = MultinameToString(abc, mn);
                            lines.Add($"delete {obj}.{name};");
                            break;
                        }
                    case 0x6C: // getslot
                        {
                            int slot = ReadU30(code, ref pos);
                            string obj = Pop(stack);
                            stack.Push($"{obj}.slot{slot}");
                            break;
                        }
                    case 0x6D: // setslot
                        {
                            int slot = ReadU30(code, ref pos);
                            string value = Pop(stack);
                            string obj = Pop(stack);
                            lines.Add($"{obj}.slot{slot} = {value};");
                            break;
                        }
                    case 0x70: // convert_s
                    case 0x73: // convert_i
                    case 0x74: // convert_u
                    case 0x75: // convert_d
                    case 0x76: // convert_b
                    case 0x77: // convert_o
                    case 0x80: // coerce
                    case 0x82: // coerce_a
                    case 0x85: // coerce_s
                        if (op == 0x80) ReadU30(code, ref pos);
                        // leave value as-is
                        break;
                    case 0x87: // astype
                        {
                            int mn = ReadU30(code, ref pos);
                            string v = Pop(stack);
                            stack.Push($"{v} as {MultinameToString(abc, mn)}");
                            break;
                        }
                    case 0x90: // negate
                        stack.Push("-(" + Pop(stack) + ")"); break;
                    case 0x91: // increment
                        stack.Push("(" + Pop(stack) + " + 1)"); break;
                    case 0x93: // decrement
                        stack.Push("(" + Pop(stack) + " - 1)"); break;
                    case 0xA0: // add
                        Bin(stack, "+"); break;
                    case 0xA1: // subtract
                        Bin(stack, "-"); break;
                    case 0xA2: // multiply
                        Bin(stack, "*"); break;
                    case 0xA3: // divide
                        Bin(stack, "/"); break;
                    case 0xA4: // modulo
                        Bin(stack, "%"); break;
                    case 0xA8: // bitand
                        Bin(stack, "&"); break;
                    case 0xA9: // bitor
                        Bin(stack, "|"); break;
                    case 0xAA: // bitxor
                        Bin(stack, "^"); break;
                    case 0xAB: // equals
                        Bin(stack, "=="); break;
                    case 0xAC: // strictequals
                        Bin(stack, "==="); break;
                    case 0xAD: // lessthan
                        Bin(stack, "<"); break;
                    case 0xAE: // lessequals
                        Bin(stack, "<="); break;
                    case 0xAF: // greaterthan
                        Bin(stack, ">"); break;
                    case 0xB0: // greaterequals
                        Bin(stack, ">="); break;
                    case 0x96: // not
                        stack.Push("!(" + Pop(stack) + ")"); break;
                    case 0x97: // bitnot
                        stack.Push("~(" + Pop(stack) + ")"); break;
                    case 0xD0: // getlocal_0
                    case 0xD1:
                    case 0xD2:
                    case 0xD3:
                        stack.Push(Local(locals, op - 0xD0)); break;
                    case 0xD4: // setlocal_0
                    case 0xD5:
                    case 0xD6:
                    case 0xD7:
                        {
                            string value = Pop(stack);
                            lines.Add($"{Local(locals, op - 0xD4)} = {value};");
                            break;
                        }
                    case 0xEF: // debug
                        ReadU8(code, ref pos);
                        ReadU30(code, ref pos);
                        ReadU8(code, ref pos);
                        ReadU30(code, ref pos);
                        break;
                    case 0xF0: // debugline
                        ReadU30(code, ref pos);
                        break;
                    case 0xF1: // debugfile
                        ReadU30(code, ref pos);
                        break;
                    case 0x10: // jump
                        {
                            int offset = ReadS24(code, ref pos);
                            lines.Add($"// goto +{offset}");
                            break;
                        }
                    case 0x11: // iftrue
                    case 0x12: // iffalse
                        {
                            int offset = ReadS24(code, ref pos);
                            string cond = Pop(stack);
                            string kw = op == 0x11 ? "if" : "if (!";
                            string close = op == 0x11 ? "" : ")";
                            lines.Add($"{kw} ({cond}{close}) {{ /* +{offset} */ }}");
                            break;
                        }
                    case 0x13: // ifeq
                    case 0x14: // ifne
                    case 0x15: // iflt
                    case 0x16: // ifle
                    case 0x17: // ifgt
                    case 0x18: // ifge
                    case 0x19: // ifstricteq
                    case 0x1A: // ifstrictne
                        {
                            int offset = ReadS24(code, ref pos);
                            string rhs = Pop(stack);
                            string lhs = Pop(stack);
                            string opsym = op switch
                            {
                                0x13 => "==",
                                0x14 => "!=",
                                0x15 => "<",
                                0x16 => "<=",
                                0x17 => ">",
                                0x18 => ">=",
                                0x19 => "===",
                                _ => "!=="
                            };
                            lines.Add($"if ({lhs} {opsym} {rhs}) {{ /* +{offset} */ }}");
                            break;
                        }
                    case 0x1B: // lookupswitch
                        {
                            Pop(stack);
                            ReadS24(code, ref pos);
                            int caseCount = ReadU30(code, ref pos);
                            for (int i = 0; i <= caseCount; i++) ReadS24(code, ref pos);
                            lines.Add("switch (...) { /* cases */ }");
                            break;
                        }
                    case 0x47: // returnvoid
                        lines.Add("return;");
                        break;
                    case 0x48: // returnvalue
                        lines.Add("return " + Pop(stack) + ";");
                        break;
                    case 0x09: // label
                    case 0x02: // nop
                        break;
                    case 0x03: // throw
                        lines.Add("throw " + Pop(stack) + ";");
                        break;
                    case 0x04: // getsuper
                        {
                            int mn = ReadU30(code, ref pos);
                            string obj = Pop(stack);
                            stack.Push($"super.{MultinameToString(abc, mn)} /* of {obj} */");
                            break;
                        }
                    case 0x05: // setsuper
                        {
                            int mn = ReadU30(code, ref pos);
                            string value = Pop(stack);
                            string obj = Pop(stack);
                            lines.Add($"super.{MultinameToString(abc, mn)} = {value}; // {obj}");
                            break;
                        }
                    case 0x1C: // pushnamespace
                        {
                            int idx = ReadU30(code, ref pos);
                            stack.Push(idx < abc.Namespaces.Count
                                ? "\"" + Escape(StringAt(abc, abc.Namespaces[idx].NameIndex)) + "\""
                                : "null");
                            break;
                        }
                    case 0x08: // kill
                        ReadU30(code, ref pos);
                        break;
                    case 0x92: // inclocal
                    case 0x94: // declocal
                        {
                            int idx = ReadU30(code, ref pos);
                            string opx = op == 0x92 ? "++" : "--";
                            lines.Add($"{opx}{Local(locals, idx)};");
                            break;
                        }
                    case 0xC0: // increment_i
                        stack.Push("((" + Pop(stack) + " as int) + 1)"); break;
                    case 0xC1: // decrement_i
                        stack.Push("((" + Pop(stack) + " as int) - 1)"); break;
                    case 0xC5: // add_i
                        Bin(stack, "+"); break;
                    case 0xC6: // subtract_i
                        Bin(stack, "-"); break;
                    case 0xC7: // multiply_i
                        Bin(stack, "*"); break;
                    default:
                        // Unknown / complex op — fall back to full bytecode listing.
                        return "";
                }
            }

            // flush leftover expressions
            while (stack.Count > 0)
            {
                string v = stack.Pop();
                if (!IsSimple(v)) lines.Add(v + ";");
            }

            if (lines.Count == 0) return "/* empty */";
            return string.Join("\n", lines);
        }

        private static bool IsSimple(string v) =>
            v is "this" or "null" or "undefined" or "true" or "false" or "NaN" or "global"
            || (v.Length > 0 && char.IsDigit(v[0]))
            || v.StartsWith('\"')
            || v.StartsWith("local", StringComparison.Ordinal);

        private static void Bin(Stack<string> stack, string op)
        {
            string rhs = Pop(stack);
            string lhs = Pop(stack);
            stack.Push($"({lhs} {op} {rhs})");
        }

        private static string Pop(Stack<string> stack) => stack.Count > 0 ? stack.Pop() : "undefined";

        private static string PopArgs(Stack<string> stack, int argc)
        {
            var list = PopArgsList(stack, argc);
            return string.Join(", ", list);
        }

        private static List<string> PopArgsList(Stack<string> stack, int argc)
        {
            var list = new List<string>(argc);
            for (int i = 0; i < argc; i++) list.Add(Pop(stack));
            list.Reverse();
            return list;
        }

        private static string Local(string[] locals, int idx)
        {
            if (idx < 0) return "local?";
            if (idx >= locals.Length)
            {
                var grown = new string[idx + 1];
                Array.Copy(locals, grown, locals.Length);
                for (int i = locals.Length; i < grown.Length; i++) grown[i] = $"local{i}";
                // can't replace caller's array — just return synthetic
                return $"local{idx}";
            }
            return locals[idx];
        }

        private static IEnumerable<string> DisassembleAvm2(AbcFile abc, byte[] code)
        {
            int pos = 0;
            int guard = 0;
            while (pos < code.Length && guard++ < 10000)
            {
                int start = pos;
                int op = code[pos++];
                string name = OpName(op);
                string arg = "";
                bool truncated = false;
                try
                {
                    switch (op)
                    {
                        case 0x24:
                            arg = " " + (sbyte)ReadU8(code, ref pos); break;
                        case 0x25:
                            arg = " " + ReadS24(code, ref pos); break;
                        case 0x2C:
                            arg = " \"" + Escape(StringAt(abc, ReadU30(code, ref pos))) + "\""; break;
                        case 0x2D:
                            {
                                int i = ReadU30(code, ref pos);
                                arg = " " + (i < abc.Ints.Count ? abc.Ints[i] : i);
                                break;
                            }
                        case 0x2E:
                            {
                                int i = ReadU30(code, ref pos);
                                arg = " " + (i < abc.Uints.Count ? abc.Uints[i] : (uint)i);
                                break;
                            }
                        case 0x2F:
                            {
                                int i = ReadU30(code, ref pos);
                                arg = " " + (i < abc.Doubles.Count ? abc.Doubles[i] : i);
                                break;
                            }
                        case 0x40:
                        case 0x58:
                        case 0x62:
                        case 0x63:
                        case 0x6C:
                        case 0x6D:
                        case 0x08:
                        case 0x92:
                        case 0x94:
                        case 0x41:
                        case 0x42:
                        case 0x49:
                        case 0x55:
                        case 0x56:
                            arg = " " + ReadU30(code, ref pos); break;
                        case 0x65:
                            arg = " " + ReadU8(code, ref pos); break;
                        case 0x46:
                        case 0x4F:
                        case 0x4A:
                        case 0x4E:
                        case 0x50:
                            {
                                int mn = ReadU30(code, ref pos);
                                int argc = ReadU30(code, ref pos);
                                arg = $" {MultinameToString(abc, mn)}, {argc}";
                                break;
                            }
                        case 0x5D:
                        case 0x5E:
                        case 0x5F:
                        case 0x60:
                        case 0x61:
                        case 0x66:
                        case 0x68:
                        case 0x6A:
                        case 0x04:
                        case 0x05:
                        case 0x80:
                        case 0x87:
                        case 0x1C:
                            arg = " " + MultinameToString(abc, ReadU30(code, ref pos)); break;
                        case 0x10:
                        case 0x11:
                        case 0x12:
                        case 0x13:
                        case 0x14:
                        case 0x15:
                        case 0x16:
                        case 0x17:
                        case 0x18:
                        case 0x19:
                        case 0x1A:
                            arg = " +" + ReadS24(code, ref pos); break;
                        case 0x1B:
                            {
                                int def = ReadS24(code, ref pos);
                                int n = ReadU30(code, ref pos);
                                arg = $" default={def} cases={n}";
                                for (int i = 0; i <= n; i++) ReadS24(code, ref pos);
                                break;
                            }
                        case 0xEF:
                            ReadU8(code, ref pos);
                            ReadU30(code, ref pos);
                            ReadU8(code, ref pos);
                            ReadU30(code, ref pos);
                            break;
                        case 0xF0:
                        case 0xF1:
                            arg = " " + ReadU30(code, ref pos); break;
                    }
                }
                catch
                {
                    arg = " /* truncated */";
                    truncated = true;
                }
                yield return $"{start:X4}: {name}{arg}";
                if (truncated) yield break;
            }
        }

        private static string OpName(int op) => op switch
        {
            0x02 => "nop",
            0x03 => "throw",
            0x04 => "getsuper",
            0x05 => "setsuper",
            0x08 => "kill",
            0x09 => "label",
            0x10 => "jump",
            0x11 => "iftrue",
            0x12 => "iffalse",
            0x13 => "ifeq",
            0x14 => "ifne",
            0x15 => "iflt",
            0x16 => "ifle",
            0x17 => "ifgt",
            0x18 => "ifge",
            0x19 => "ifstricteq",
            0x1A => "ifstrictne",
            0x1B => "lookupswitch",
            0x1C => "pushnamespace",
            0x1D => "popscope",
            0x20 => "pushnull",
            0x21 => "pushundefined",
            0x24 => "pushbyte",
            0x25 => "pushshort",
            0x26 => "pushtrue",
            0x27 => "pushfalse",
            0x28 => "pushnan",
            0x29 => "pop",
            0x2A => "dup",
            0x2B => "swap",
            0x2C => "pushstring",
            0x2D => "pushint",
            0x2E => "pushuint",
            0x2F => "pushdouble",
            0x30 => "pushscope",
            0x32 => "pushwith",
            0x40 => "newfunction",
            0x41 => "call",
            0x42 => "construct",
            0x46 => "callproperty",
            0x47 => "returnvoid",
            0x48 => "returnvalue",
            0x49 => "constructsuper",
            0x4A => "constructprop",
            0x4F => "callpropvoid",
            0x55 => "newobject",
            0x56 => "newarray",
            0x58 => "newclass",
            0x5D => "findpropstrict",
            0x5E => "findproperty",
            0x60 => "getlex",
            0x61 => "setproperty",
            0x62 => "getlocal",
            0x63 => "setlocal",
            0x64 => "getglobalscope",
            0x65 => "getscopeobject",
            0x66 => "getproperty",
            0x68 => "initproperty",
            0x6A => "deleteproperty",
            0x6C => "getslot",
            0x6D => "setslot",
            0x70 => "convert_s",
            0x73 => "convert_i",
            0x74 => "convert_u",
            0x75 => "convert_d",
            0x76 => "convert_b",
            0x80 => "coerce",
            0x82 => "coerce_a",
            0x85 => "coerce_s",
            0x87 => "astype",
            0x90 => "negate",
            0x91 => "increment",
            0x92 => "inclocal",
            0x93 => "decrement",
            0x94 => "declocal",
            0x96 => "not",
            0x97 => "bitnot",
            0xA0 => "add",
            0xA1 => "subtract",
            0xA2 => "multiply",
            0xA3 => "divide",
            0xA4 => "modulo",
            0xA8 => "bitand",
            0xA9 => "bitor",
            0xAA => "bitxor",
            0xAB => "equals",
            0xAC => "strictequals",
            0xAD => "lessthan",
            0xAE => "lessequals",
            0xAF => "greaterthan",
            0xB0 => "greaterequals",
            0xC0 => "increment_i",
            0xC1 => "decrement_i",
            0xC5 => "add_i",
            0xC6 => "subtract_i",
            0xC7 => "multiply_i",
            0xD0 => "getlocal_0",
            0xD1 => "getlocal_1",
            0xD2 => "getlocal_2",
            0xD3 => "getlocal_3",
            0xD4 => "setlocal_0",
            0xD5 => "setlocal_1",
            0xD6 => "setlocal_2",
            0xD7 => "setlocal_3",
            0xEF => "debug",
            0xF0 => "debugline",
            0xF1 => "debugfile",
            _ => $"op_{op:X2}"
        };

        private static int ReadU8(byte[] code, ref int pos) =>
            pos < code.Length ? code[pos++] : 0;

        private static int ReadU30(byte[] code, ref int pos)
        {
            uint result = 0;
            for (int i = 0; i < 5; i++)
            {
                uint b = (uint)ReadU8(code, ref pos);
                result |= (b & 0x7Fu) << (7 * i);
                if ((b & 0x80) == 0) break;
            }
            return (int)(result & 0x3FFFFFFF);
        }

        private static int ReadS24(byte[] code, ref int pos)
        {
            int b0 = ReadU8(code, ref pos);
            int b1 = ReadU8(code, ref pos);
            int b2 = ReadU8(code, ref pos);
            int v = b0 | (b1 << 8) | (b2 << 16);
            if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
            return v;
        }

        private static string DisassembleAs2(List<byte[]> blocks)
        {
            var sb = new StringBuilder();
            for (int b = 0; b < blocks.Count; b++)
            {
                if (b > 0) sb.AppendLine();
                sb.AppendLine($"// DoAction / DoInitAction #{b}");
                byte[] data = blocks[b];
                int pos = 0;
                int guard = 0;
                while (pos < data.Length && guard++ < 5000)
                {
                    int action = data[pos++];
                    if (action == 0) { sb.AppendLine("End"); break; }
                    int length = 0;
                    if (action >= 0x80)
                    {
                        if (pos + 1 >= data.Length) break;
                        length = data[pos] | (data[pos + 1] << 8);
                        pos += 2;
                    }
                    string name = As2Name(action);
                    string detail = "";
                    if (length > 0 && pos + length <= data.Length)
                    {
                        if (action == 0x83) // ActionGetURL
                        {
                            int end = pos + length;
                            string url = ReadCString(data, ref pos, end - pos);
                            string target = ReadCString(data, ref pos, end - pos);
                            detail = $" \"{url}\" \"{target}\"";
                            pos = end;
                            length = 0;
                        }
                        else if (action == 0x88) // ConstantPool
                        {
                            int count = data[pos] | (data[pos + 1] << 8);
                            detail = $" [{count} strings]";
                        }
                        else if (action == 0x96) // Push
                        {
                            detail = " " + DescribeAs2Push(data, pos, length);
                        }
                        pos += length;
                    }
                    sb.AppendLine($"{name}{detail}");
                }
            }
            return sb.ToString();
        }

        private static string DescribeAs2Push(byte[] data, int pos, int length)
        {
            var parts = new List<string>();
            int end = pos + length;
            int p = pos;
            while (p < end)
            {
                int type = data[p++];
                switch (type)
                {
                    case 0:
                        parts.Add("\"" + Escape(ReadCString(data, ref p, end - p)) + "\"");
                        break;
                    case 1:
                        if (p + 4 <= end)
                        {
                            float f = BitConverter.ToSingle(data, p);
                            parts.Add(f.ToString(CultureInfo.InvariantCulture));
                            p += 4;
                        }
                        break;
                    case 2: parts.Add("null"); break;
                    case 3: parts.Add("undefined"); break;
                    case 4:
                        parts.Add("reg" + data[p++]); break;
                    case 5:
                        parts.Add(data[p++] != 0 ? "true" : "false"); break;
                    case 6:
                        if (p + 8 <= end)
                        {
                            double d = BitConverter.ToDouble(data, p);
                            parts.Add(d.ToString(CultureInfo.InvariantCulture));
                            p += 8;
                        }
                        break;
                    case 7:
                        if (p + 4 <= end)
                        {
                            int i = BitConverter.ToInt32(data, p);
                            parts.Add(i.ToString(CultureInfo.InvariantCulture));
                            p += 4;
                        }
                        break;
                    case 8:
                        parts.Add("const" + data[p++]); break;
                    case 9:
                        if (p + 1 < end)
                        {
                            int idx = data[p] | (data[p + 1] << 8);
                            parts.Add("const" + idx);
                            p += 2;
                        }
                        break;
                    default:
                        p = end;
                        break;
                }
            }
            return string.Join(", ", parts);
        }

        private static string ReadCString(byte[] data, ref int pos, int max)
        {
            var sb = new StringBuilder();
            int end = Math.Min(data.Length, pos + Math.Max(0, max));
            while (pos < end)
            {
                byte b = data[pos++];
                if (b == 0) break;
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        private static string As2Name(int action) => action switch
        {
            0x04 => "NextFrame",
            0x05 => "PreviousFrame",
            0x06 => "Play",
            0x07 => "Stop",
            0x08 => "ToggleQuality",
            0x09 => "StopSounds",
            0x0A => "Add",
            0x0B => "Subtract",
            0x0C => "Multiply",
            0x0D => "Divide",
            0x0E => "Equals",
            0x0F => "Less",
            0x10 => "And",
            0x11 => "Or",
            0x12 => "Not",
            0x13 => "StringEquals",
            0x14 => "StringLength",
            0x15 => "StringExtract",
            0x17 => "Pop",
            0x18 => "ToInteger",
            0x1C => "GetVariable",
            0x1D => "SetVariable",
            0x20 => "SetTarget2",
            0x21 => "StringAdd",
            0x22 => "GetProperty",
            0x23 => "SetProperty",
            0x24 => "CloneSprite",
            0x25 => "RemoveSprite",
            0x26 => "Trace",
            0x27 => "StartDrag",
            0x28 => "EndDrag",
            0x29 => "StringLess",
            0x30 => "RandomNumber",
            0x31 => "MBStringLength",
            0x32 => "CharToAscii",
            0x33 => "AsciiToChar",
            0x34 => "GetTime",
            0x35 => "MBStringExtract",
            0x36 => "MBCharToAscii",
            0x37 => "MBAsciiToChar",
            0x3A => "Delete",
            0x3B => "Delete2",
            0x3C => "DefineLocal",
            0x3D => "CallFunction",
            0x3E => "Return",
            0x3F => "Modulo",
            0x40 => "NewObject",
            0x41 => "DefineLocal2",
            0x42 => "InitArray",
            0x43 => "InitObject",
            0x44 => "TypeOf",
            0x45 => "TargetPath",
            0x46 => "Enumerate",
            0x47 => "Add2",
            0x48 => "Less2",
            0x49 => "Equals2",
            0x4A => "ToNumber",
            0x4B => "ToString",
            0x4C => "PushDuplicate",
            0x4D => "StackSwap",
            0x4E => "GetMember",
            0x4F => "SetMember",
            0x50 => "Increment",
            0x51 => "Decrement",
            0x52 => "CallMethod",
            0x53 => "NewMethod",
            0x54 => "InstanceOf",
            0x55 => "Enumerate2",
            0x60 => "BitAnd",
            0x61 => "BitOr",
            0x62 => "BitXor",
            0x63 => "BitLShift",
            0x64 => "BitRShift",
            0x65 => "BitURShift",
            0x66 => "StrictEquals",
            0x67 => "Greater",
            0x68 => "StringGreater",
            0x81 => "GotoFrame",
            0x83 => "GetURL",
            0x87 => "StoreRegister",
            0x88 => "ConstantPool",
            0x8A => "WaitForFrame",
            0x8B => "SetTarget",
            0x8C => "GotoLabel",
            0x8D => "WaitForFrame2",
            0x8E => "DefineFunction2",
            0x94 => "With",
            0x96 => "Push",
            0x99 => "Jump",
            0x9A => "GetURL2",
            0x9B => "DefineFunction",
            0x9D => "If",
            0x9E => "Call",
            0x9F => "GotoFrame2",
            _ => $"Action_{action:X2}"
        };
    }
}
