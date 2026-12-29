using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hanhua10Rollback
{
    [BepInPlugin("com.hanhua10.rollback", "Hanhua10 Rollback", "1.1.0")]
    public class RollbackPlugin : BaseUnityPlugin
    {
        static string OutFile;
        static readonly StringBuilder Sb = new StringBuilder();
        static bool engineDone;
        static Assembly naniAsm;
        static Type engineType;
        static object stateManager;

        void Awake()
        {
            try
            {
                OutFile = Path.Combine(Paths.GameRootPath, "Hanhua10-Rollback-Probe.txt");
                W("=== Hanhua10 Rollback v1.1 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
                naniAsm = FindNaninovel();
                W("Naninovel assembly: " + (naniAsm == null ? "NOT FOUND" : naniAsm.FullName));
                if (naniAsm != null)
                {
                    engineType = naniAsm.GetType("Naninovel.Engine");
                    DumpRollbackTypes();
                }
                Flush();
                Logger.LogInfo("Hanhua10 Rollback loaded, probe: " + OutFile);
            }
            catch (Exception ex)
            {
                W("AWAKE_ERR " + ex);
                Flush();
                Logger.LogError("Hanhua10 Rollback awake error: " + ex);
            }
        }

        void Update()
        {
            if (!engineDone)
            {
                try
                {
                    if (naniAsm == null || engineType == null) return;
                    PropertyInfo initProp = engineType.GetProperty("Initialized", BindingFlags.Public | BindingFlags.Static);
                    if (initProp == null) { W("Engine.Initialized NOT FOUND"); Flush(); engineDone = true; return; }
                    if (!(bool)initProp.GetValue(null, null)) return;
                    engineDone = true;
                    W("");
                    W("=== ENGINE INITIALIZED ===");
                    EnableRollback();
                    Flush();
                    Logger.LogInfo("Hanhua10 Rollback enabled.");
                }
                catch (Exception ex)
                {
                    W("INIT_ERR " + ex);
                    Flush();
                    engineDone = true;
                }
                return;
            }

            try
            {
                var kb = Keyboard.current;
                if (kb != null && kb.pageUpKey != null && kb.pageUpKey.wasPressedThisFrame) TryRollback("PageUp");
                var ms = Mouse.current;
                if (ms != null && ms.backButton != null && ms.backButton.wasPressedThisFrame) TryRollback("鼠标侧键");
            }
            catch (Exception ex)
            {
                W("INPUT_ERR " + ex.Message);
                Flush();
            }
        }

        static void TryRollback(string src)
        {
            try
            {
                if (stateManager == null) { W("HOTKEY " + src + " -> 状态管理器不可用"); Flush(); return; }
                Type t = stateManager.GetType();
                MethodInfo m = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                .FirstOrDefault(x => x.Name == "Rollback" && x.GetParameters().Length == 0);
                if (m != null) { m.Invoke(stateManager, null); W("HOTKEY " + src + " -> 已调用 " + m.Name + "()"); Flush(); return; }
                m = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                     .FirstOrDefault(x => x.Name == "HandleRollbackInputStart" && x.GetParameters().Length == 0);
                if (m != null) { m.Invoke(stateManager, null); W("HOTKEY " + src + " -> 已调用 " + m.Name + "()"); Flush(); return; }
                W("HOTKEY " + src + " -> 未找到无参回滚入口，请用引擎默认输入（B 键 / 滚轮下）");
                Flush();
            }
            catch (Exception ex)
            {
                W("HOTKEY_ERR " + src + " " + ex.Message);
                Flush();
            }
        }

        static void EnableRollback()
        {
            Type stateCfg = naniAsm.GetType("Naninovel.StateConfiguration");
            if (stateCfg != null)
            {
                MethodInfo getCfg = engineType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "GetConfiguration" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                if (getCfg != null)
                {
                    object cfg = getCfg.MakeGenericMethod(stateCfg).Invoke(null, null);
                    if (cfg != null)
                    {
                        foreach (string name in new[] { "EnableStateRollback", "StateRollbackSteps", "SavedRollbackSteps", "RecoveryRollback" })
                            W("  cfg." + name + " = " + ReadMember(cfg, name));
                        if (!ToBool(ReadMember(cfg, "EnableStateRollback")))
                            W("  >> EnableStateRollback 置为 true：" + TrySetMember(cfg, "EnableStateRollback", true) + "，现值=" + ReadMember(cfg, "EnableStateRollback"));
                        int steps = ToInt(ReadMember(cfg, "StateRollbackSteps"));
                        if (steps < 256)
                            W("  >> StateRollbackSteps 提升到 512：" + TrySetMember(cfg, "StateRollbackSteps", 512) + "，现值=" + ReadMember(cfg, "StateRollbackSteps"));
                        int saved = ToInt(ReadMember(cfg, "SavedRollbackSteps"));
                        if (saved < 64)
                            W("  >> SavedRollbackSteps 提升到 128：" + TrySetMember(cfg, "SavedRollbackSteps", 128) + "，现值=" + ReadMember(cfg, "SavedRollbackSteps"));
                    }
                }
                else W("  Engine.GetConfiguration<T>() NOT FOUND");
            }

            Type istate = naniAsm.GetType("Naninovel.IStateManager");
            if (istate != null)
            {
                MethodInfo getSvc = engineType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "GetService" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                if (getSvc != null)
                {
                    stateManager = getSvc.MakeGenericMethod(istate).Invoke(null, null);
                    W("  IStateManager = " + (stateManager == null ? "null" : stateManager.GetType().FullName));
                    if (stateManager != null)
                    {
                        object cur = ReadMember(stateManager, "AllowPlayerRollback");
                        W("  sm.AllowPlayerRollback = " + cur);
                        if (cur is bool && !(bool)cur)
                            W("  >> AllowPlayerRollback 置为 true：" + TrySetMember(stateManager, "AllowPlayerRollback", true));
                    }
                }
                else W("  Engine.GetService<T>() NOT FOUND");
            }
        }

        static void DumpRollbackTypes()
        {
            Type[] types;
            try { types = naniAsm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }

            foreach (Type t in types)
            {
                bool hit = false;
                try
                {
                    foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (m.Name.IndexOf("Rollback", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            m.Name.IndexOf("Rewind", StringComparison.OrdinalIgnoreCase) >= 0)
                        { hit = true; break; }
                    }
                }
                catch { }
                if (!hit) continue;

                W("");
                W("### TYPE " + t.FullName);
                try
                {
                    foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                        W("  F " + f.FieldType.Name + " " + f.Name + (f.IsStatic ? " [static]" : ""));
                    foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                        W("  P " + p.PropertyType.Name + " " + p.Name + (p.CanRead ? " get" : "") + (p.CanWrite ? " set" : ""));
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (m.IsSpecialName) continue;
                        string ps = string.Join(", ", m.GetParameters().Select(x => x.ParameterType.Name + " " + x.Name).ToArray());
                        W("  M " + m.ReturnType.Name + " " + m.Name + "(" + ps + ")" + (m.IsStatic ? " [static]" : "") + (m.IsPublic ? "" : " [nonpublic]"));
                    }
                }
                catch (Exception ex) { W("  DUMP_ERR " + ex.Message); }
            }
        }

        static Assembly FindNaninovel()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = a.GetName().Name;
                if (n.IndexOf("Naninovel", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("Common", StringComparison.OrdinalIgnoreCase) < 0)
                    return a;
            }
            return null;
        }

        static object ReadMember(object obj, string name)
        {
            Type t = obj.GetType();
            PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanRead) { try { return p.GetValue(obj, null); } catch (Exception e) { return "ERR:" + e.Message; } }
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) { try { return f.GetValue(obj); } catch (Exception e) { return "ERR:" + e.Message; } }
            string camel = name.Length > 0 ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name;
            f = t.GetField(camel, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) { try { return f.GetValue(obj); } catch (Exception e) { return "ERR:" + e.Message; } }
            return "<无此成员>";
        }

        static bool TrySetMember(object obj, string name, object value)
        {
            Type t = obj.GetType();
            PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanWrite) { try { p.SetValue(obj, value, null); return true; } catch { } }
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) { try { f.SetValue(obj, value); return true; } catch { } }
            string camel = name.Length > 0 ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name;
            f = t.GetField(camel, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) { try { f.SetValue(obj, value); return true; } catch { } }
            return false;
        }

        static bool ToBool(object o) { try { return o is bool && (bool)o; } catch { return false; } }
        static int ToInt(object o) { try { return o is int ? (int)o : 0; } catch { return 0; } }

        static void W(string s) { Sb.AppendLine(s); }

        static void Flush()
        {
            try { File.AppendAllText(OutFile, Sb.ToString(), new UTF8Encoding(false)); }
            catch { }
            Sb.Length = 0;
        }
    }
}
