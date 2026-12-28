using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using SoloStone;

// A generic and a nested class: BindingScan reads these from metadata, ClientBindings from reflection, and the two must spell them alike.
class BindingFixture<T>
{
    public T Value; public List<T>[] Lists; public Dictionary<string,T> Map; public static int Count; public int[,] Grid;
    public class Inner { public T Held; public void Use(T item,BindingFixture<T>.Inner other) { } }
    public void Plain() { }
    public int Overload(int a) => a;
    public int Overload(ref string a,out long b,params object[] rest) { b=0; return 0; }
    public U Generic<U>(U one,List<U> many,T owner) => one;
    public T Property { get; set; }
    public BindingFixture(T value) { Value=value; }
    public static void Pointer(IntPtr p,bool? flag,DayOfWeek day,(int,string) tuple) { }
    public System.Collections.IEnumerator Iterate() { yield return 1; }
}
class BindingFixtureChild : BindingFixture<int>
{
    public enum NestedMode { Invalid = -1, Ready = 7 }
    public enum BigFlags : ulong { Max = 18446744073709551615UL }
    public BindingFixtureChild() : base(1) { }
}
enum BindingFixtureEnum { Neg = -2, Zero = 0, Alpha = 5 }

static partial class Program
{
    static readonly ClientBindings.Client ThisProcess=new ClientBindings.Client {
        Assembly=name=>AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name==name),
        Type=(assembly,name)=>AppDomain.CurrentDomain.GetAssemblies().Where(a=>assembly=="*" || a.GetName().Name==assembly).Select(a=>a.GetType(name,false)).FirstOrDefault(t=>t!=null),
        Iterator=method=>method.Name=="Iterate"
    };
    static string[] FixtureRows() {
        string own=typeof(BindingFixture<>).Assembly.GetName().Name, dll=typeof(BindingFixture<>).Assembly.Location;
        var rows=new List<string>();
        using(var pe=new PEReader(File.OpenRead(dll))) {
            var md=pe.GetMetadataReader();
            foreach(var h in md.TypeDefinitions) {
                string name=BindingScan.TypeName(md,h);
                if(!name.StartsWith("BindingFixture",StringComparison.Ordinal) || name.Contains("<>") || name.Contains("<Iterate>")) continue;
                var def=md.GetTypeDefinition(h);
                rows.Add("T\t"+own+"\t"+name+"\t\t");
                foreach(var f in def.GetFields()) { var field=md.GetFieldDefinition(f); string n=md.GetString(field.Name); if(!n.StartsWith("<",StringComparison.Ordinal)) rows.Add("F\t"+own+"\t"+name+"\t"+n+"\t"+BindingScan.Signature(md,field)); }
                foreach(var m in def.GetMethods()) { var method=md.GetMethodDefinition(m); string n=md.GetString(method.Name); rows.Add((n==".ctor"?"C":"M")+"\t"+own+"\t"+name+"\t"+n+"\t"+BindingScan.Signature(md,method)); }
            }
        }
        return rows.ToArray();
    }
    // A throwaway plugin that binds the way the real one does: a constant target, a target through a helper, a target it cannot know.
    // A plugin with an entry class, the ways the runtime reaches code without a call token, and optionally code nothing reaches.
    static string CraftReach(string dir,bool withOrphan,out string client,bool unreadLookup=false,bool shopTable=false) {
        Directory.CreateDirectory(dir);
        string harmonyDll=Path.Combine(dir,"0Harmony.dll"), bepinDll=Path.Combine(dir,"BepInEx.dll"), gameDll=Path.Combine(dir,"client","Client.Game.dll"); client=gameDll; Directory.CreateDirectory(Path.GetDirectoryName(gameDll));
        var harmony=new PersistedAssemblyBuilder(new AssemblyName("0Harmony"),typeof(object).Assembly); var hm=harmony.DefineDynamicModule("m");
        var tools=hm.DefineType("HarmonyLib.AccessTools",TypeAttributes.Public|TypeAttributes.Abstract|TypeAttributes.Sealed);
        var body=tools.DefineMethod("Method",MethodAttributes.Public|MethodAttributes.Static,typeof(MethodInfo),new[]{typeof(Type),typeof(string)}).GetILGenerator(); body.Emit(OpCodes.Ldnull); body.Emit(OpCodes.Ret);
        tools.CreateType(); harmony.Save(harmonyDll);
        var bepin=new PersistedAssemblyBuilder(new AssemblyName("BepInEx"),typeof(object).Assembly); var bm=bepin.DefineDynamicModule("m");
        var pluginBase=bm.DefineType("BepInEx.BaseUnityPlugin",TypeAttributes.Public); pluginBase.DefineDefaultConstructor(MethodAttributes.Public); pluginBase.CreateType(); bepin.Save(bepinDll);
        var method=Assembly.LoadFile(harmonyDll).GetType("HarmonyLib.AccessTools").GetMethod("Method"); var entryBase=Assembly.LoadFile(bepinDll).GetType("BepInEx.BaseUnityPlugin");
        StripClient(gameDll,"Direct","ViaHelper","LoopFirst","LoopSecond");
        var game=AssemblyLoadContextFor(gameDll).GetType("Game.Target"); var typeFromHandle=typeof(Type).GetMethod("GetTypeFromHandle");
        var plugin=new PersistedAssemblyBuilder(new AssemblyName("Reach"),typeof(object).Assembly); var module=plugin.DefineDynamicModule("m");
        Action<ILGenerator,string> bind=(il,name)=>{ il.Emit(OpCodes.Ldtoken,game); il.Emit(OpCodes.Call,typeFromHandle); il.Emit(OpCodes.Ldstr,name); il.Emit(OpCodes.Call,method); il.Emit(OpCodes.Pop); };
        const MethodAttributes Static=MethodAttributes.Public|MethodAttributes.Static;
        // A Harmony patch, named by string with its type in the same body.
        var hooks=module.DefineType("Hooks",TypeAttributes.Public); var prefix=hooks.DefineMethod("Prefix",Static,typeof(void),Type.EmptyTypes).GetILGenerator(); bind(prefix,"Direct"); prefix.Emit(OpCodes.Ret);
        // Installed by a built name, "Prefix" + a suffix.
        hooks.DefineMethod("PrefixBuilt",Static,typeof(void),Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
        // A patch named by string with its type inside the helper the name is passed to.
        var far=module.DefineType("FarHooks",TypeAttributes.Public); var farPrefix=far.DefineMethod("FarPrefix",Static,typeof(void),Type.EmptyTypes).GetILGenerator(); bind(farPrefix,"LoopFirst"); farPrefix.Emit(OpCodes.Ret);
        var helpers=module.DefineType("Helpers",TypeAttributes.Public); var helper=helpers.DefineMethod("PatchFar",Static,typeof(void),new[]{typeof(string)}); var hi=helper.GetILGenerator(); hi.Emit(OpCodes.Ldtoken,far); hi.Emit(OpCodes.Pop); hi.Emit(OpCodes.Ret);
        // A component: touching the type is all the plugin does, and the runtime calls the rest.
        var component=module.DefineType("Comp",TypeAttributes.Public); component.DefineDefaultConstructor(MethodAttributes.Public); var update=component.DefineMethod("Update",MethodAttributes.Public,typeof(void),Type.EmptyTypes).GetILGenerator(); bind(update,"LoopSecond"); update.Emit(OpCodes.Ret);
        // A public accessor only a serializer calls.
        var saved=component.DefineMethod("get_Saved",MethodAttributes.Public|MethodAttributes.SpecialName,typeof(int),Type.EmptyTypes).GetILGenerator(); saved.Emit(OpCodes.Ldc_I4_0); saved.Emit(OpCodes.Ret);
        TypeBuilder lookups=null, shop=null;
        if(unreadLookup) {
            lookups=module.DefineType("Lookups",TypeAttributes.Public);
            var held=lookups.DefineField("Held",typeof(MethodInfo),FieldAttributes.Public|FieldAttributes.Static); var read=lookups.DefineField("ReadOne",typeof(MethodInfo),FieldAttributes.Public|FieldAttributes.Static);
            var init=lookups.DefineTypeInitializer().GetILGenerator(); init.Emit(OpCodes.Ldnull); init.Emit(OpCodes.Stsfld,held); init.Emit(OpCodes.Ldnull); init.Emit(OpCodes.Stsfld,read); init.Emit(OpCodes.Ret);
            var reader=lookups.DefineMethod("Update",MethodAttributes.Public,typeof(void),Type.EmptyTypes).GetILGenerator(); reader.Emit(OpCodes.Ldsfld,read); reader.Emit(OpCodes.Pop); reader.Emit(OpCodes.Ret);
        }
        if(shopTable) {
            // NativeShop's row table: a ui row binds on use, so a row no string names has no user.
            shop=module.DefineType("NativeShop",TypeAttributes.Public);
            var table=shop.DefineField("ReflectionBindings",typeof(string[][]),FieldAttributes.Private|FieldAttributes.Static);
            var init=shop.DefineTypeInitializer().GetILGenerator();
            string[][] rows={new[]{"Method","Game.Target","LoopFirst","*","","ui"},new[]{"Method","Game.Target","ViaHelper","*","","ui"}};
            init.Emit(OpCodes.Ldc_I4,rows.Length); init.Emit(OpCodes.Newarr,typeof(string[]));
            for(int r=0;r<rows.Length;r++) {
                init.Emit(OpCodes.Dup); init.Emit(OpCodes.Ldc_I4,r); init.Emit(OpCodes.Ldc_I4,rows[r].Length); init.Emit(OpCodes.Newarr,typeof(string));
                for(int c=0;c<rows[r].Length;c++) { init.Emit(OpCodes.Dup); init.Emit(OpCodes.Ldc_I4,c); init.Emit(OpCodes.Ldstr,rows[r][c]); init.Emit(OpCodes.Stelem_Ref); }
                init.Emit(OpCodes.Stelem_Ref);
            }
            init.Emit(OpCodes.Stsfld,table); init.Emit(OpCodes.Ret);
        }
        var entry=module.DefineType("Entry",TypeAttributes.Public,entryBase); entry.DefineDefaultConstructor(MethodAttributes.Public);
        var awake=entry.DefineMethod("Awake",MethodAttributes.Private,typeof(void),Type.EmptyTypes).GetILGenerator();
        awake.Emit(OpCodes.Ldtoken,hooks); awake.Emit(OpCodes.Pop); awake.Emit(OpCodes.Ldstr,"Prefix"); awake.Emit(OpCodes.Pop);
        awake.Emit(OpCodes.Ldstr,"FarPrefix"); awake.Emit(OpCodes.Call,helper);
        awake.Emit(OpCodes.Ldtoken,component); awake.Emit(OpCodes.Pop);
        if(lookups!=null) { awake.Emit(OpCodes.Ldtoken,lookups); awake.Emit(OpCodes.Pop); }
        // The string that would keep the orphan alive if any string named any method of that name.
        awake.Emit(OpCodes.Ldstr,"OrphanRun"); awake.Emit(OpCodes.Pop); awake.Emit(OpCodes.Ret);
        TypeBuilder orphan=null;
        if(withOrphan) { orphan=module.DefineType("Orphan",TypeAttributes.Public); var run=orphan.DefineMethod("OrphanRun",Static,typeof(void),Type.EmptyTypes).GetILGenerator(); bind(run,"ViaHelper"); run.Emit(OpCodes.Ret); }
        hooks.CreateType(); far.CreateType(); helpers.CreateType(); component.CreateType(); entry.CreateType(); orphan?.CreateType(); lookups?.CreateType(); shop?.CreateType();
        string dll=Path.Combine(dir,"reach.dll"); plugin.Save(dll); return dll;
    }
    static string CraftBinder(string dir,bool withUnknown,out string client,bool bodyFixture=false) {
        Directory.CreateDirectory(dir);
        string harmonyDll=Path.Combine(dir,"0Harmony.dll"), gameDll=Path.Combine(dir,"client","Client.Game.dll"); client=gameDll; Directory.CreateDirectory(Path.GetDirectoryName(gameDll));
        var harmony=new PersistedAssemblyBuilder(new AssemblyName("0Harmony"),typeof(object).Assembly);
        var module=harmony.DefineDynamicModule("m");
        var tools=module.DefineType("HarmonyLib.AccessTools",TypeAttributes.Public|TypeAttributes.Abstract|TypeAttributes.Sealed);
        var lookup=tools.DefineMethod("Method",MethodAttributes.Public|MethodAttributes.Static,typeof(MethodInfo),new[]{typeof(Type),typeof(string)}).GetILGenerator(); lookup.Emit(OpCodes.Ldnull); lookup.Emit(OpCodes.Ret);
        var patches=module.DefineType("HarmonyLib.Harmony",TypeAttributes.Public|TypeAttributes.Abstract|TypeAttributes.Sealed);
        var patchBody=patches.DefineMethod("Patch",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(MethodBase)}).GetILGenerator(); patchBody.Emit(OpCodes.Ret);
        tools.CreateType(); patches.CreateType(); harmony.Save(harmonyDll);
        var loaded=Assembly.LoadFile(harmonyDll);
        var method=loaded.GetType("HarmonyLib.AccessTools").GetMethod("Method"); var patch=loaded.GetType("HarmonyLib.Harmony").GetMethod("Patch");
        if(bodyFixture) {
            var lib=new PersistedAssemblyBuilder(new AssemblyName("Client.Game"),typeof(object).Assembly);
            var mod=lib.DefineDynamicModule("m");
            var baseType=mod.DefineType("Game.Base",TypeAttributes.Public|TypeAttributes.Abstract);
            baseType.DefineMethod("Target",MethodAttributes.Public|MethodAttributes.Abstract|MethodAttributes.Virtual,typeof(void),Type.EmptyTypes);
            baseType.DefineMethod("Overloaded",MethodAttributes.Public|MethodAttributes.Abstract|MethodAttributes.Virtual,typeof(void),Type.EmptyTypes);
            baseType.DefineMethod("Overloaded",MethodAttributes.Public,typeof(void),new[]{typeof(int)}).GetILGenerator().Emit(OpCodes.Ret);
            var derived=mod.DefineType("Game.Derived",TypeAttributes.Public,baseType);
            derived.DefineMethod("Target",MethodAttributes.Public|MethodAttributes.Virtual,typeof(void),Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            derived.DefineMethod("Overloaded",MethodAttributes.Public|MethodAttributes.Virtual,typeof(void),Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            baseType.CreateType(); derived.CreateType(); lib.Save(gameDll);
        } else StripClient(gameDll,"Direct","ViaHelper","LoopFirst","LoopSecond");
        var gameAssembly=AssemblyLoadContextFor(gameDll); var gameType=gameAssembly.GetType(bodyFixture?"Game.Base":"Game.Target");
        var plugin=new PersistedAssemblyBuilder(new AssemblyName("Binder"),typeof(object).Assembly);
        var p=plugin.DefineDynamicModule("m").DefineType("Binder",TypeAttributes.Public);
        var typeFromHandle=typeof(Type).GetMethod("GetTypeFromHandle");
        var helper=p.DefineMethod("Hook",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(Type),typeof(string)});
        var h=helper.GetILGenerator(); h.Emit(OpCodes.Ldarg_0); h.Emit(OpCodes.Ldarg_1); h.Emit(OpCodes.Call,method); h.Emit(OpCodes.Call,patch); h.Emit(OpCodes.Ret);
        var run=p.DefineMethod("Run",MethodAttributes.Public|MethodAttributes.Static,typeof(void),Type.EmptyTypes).GetILGenerator();
        if(bodyFixture) {
            run.Emit(OpCodes.Ldtoken,gameType); run.Emit(OpCodes.Call,typeFromHandle); run.Emit(OpCodes.Ldstr,"Target"); run.Emit(OpCodes.Call,helper);
            run.Emit(OpCodes.Ldtoken,gameAssembly.GetType("Game.Derived")); run.Emit(OpCodes.Call,typeFromHandle); run.Emit(OpCodes.Ldstr,"Target"); run.Emit(OpCodes.Call,method); run.Emit(OpCodes.Call,patch);
            run.Emit(OpCodes.Ret); p.CreateType(); string fixture=Path.Combine(dir,"binder.dll"); plugin.Save(fixture); return fixture;
        }
        run.Emit(OpCodes.Ldtoken,gameType); run.Emit(OpCodes.Call,typeFromHandle); run.Emit(OpCodes.Ldstr,"Direct"); run.Emit(OpCodes.Call,method); run.Emit(OpCodes.Call,patch);
        run.Emit(OpCodes.Ldtoken,gameType); run.Emit(OpCodes.Call,typeFromHandle); run.Emit(OpCodes.Ldstr,"ViaHelper"); run.Emit(OpCodes.Call,helper);
        // foreach over a literal array: every element is a target, not only the one the loop index starts at.
        var names=run.DeclareLocal(typeof(string[])); var index=run.DeclareLocal(typeof(int));
        run.Emit(OpCodes.Ldc_I4_2); run.Emit(OpCodes.Newarr,typeof(string));
        run.Emit(OpCodes.Dup); run.Emit(OpCodes.Ldc_I4_0); run.Emit(OpCodes.Ldstr,"LoopFirst"); run.Emit(OpCodes.Stelem_Ref);
        run.Emit(OpCodes.Dup); run.Emit(OpCodes.Ldc_I4_1); run.Emit(OpCodes.Ldstr,"LoopSecond"); run.Emit(OpCodes.Stelem_Ref);
        run.Emit(OpCodes.Stloc,names); run.Emit(OpCodes.Ldc_I4_0); run.Emit(OpCodes.Stloc,index);
        run.Emit(OpCodes.Ldtoken,gameType); run.Emit(OpCodes.Call,typeFromHandle); run.Emit(OpCodes.Ldloc,names); run.Emit(OpCodes.Ldloc,index); run.Emit(OpCodes.Ldelem_Ref); run.Emit(OpCodes.Call,method); run.Emit(OpCodes.Call,patch);
        // A type no client DLL here holds, known only by name.
        run.Emit(OpCodes.Ldstr,"Absent.Type"); run.Emit(OpCodes.Call,typeof(Type).GetMethod("GetType",new[]{typeof(string)})); run.Emit(OpCodes.Ldstr,"Member"); run.Emit(OpCodes.Call,method); run.Emit(OpCodes.Call,patch);
        run.Emit(OpCodes.Ret);
        if(withUnknown) { var u=p.DefineMethod("FromElsewhere",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(MethodBase)}).GetILGenerator(); u.Emit(OpCodes.Ldarg_0); u.Emit(OpCodes.Call,patch); u.Emit(OpCodes.Ret); }
        p.CreateType();
        string dll=Path.Combine(dir,"binder.dll"); plugin.Save(dll); return dll;
    }
    static Assembly AssemblyLoadContextFor(string file) => new System.Runtime.Loader.AssemblyLoadContext(Guid.NewGuid().ToString(),true).LoadFromAssemblyPath(file);
    static void StripClient(string client,params string[] keep) {
        var lib=new PersistedAssemblyBuilder(new AssemblyName("Client.Game"),typeof(object).Assembly);
        var t=lib.DefineDynamicModule("m").DefineType("Game.Target",TypeAttributes.Public);
        foreach(string name in keep) { var il=t.DefineMethod(name,MethodAttributes.Public|MethodAttributes.Static).GetILGenerator(); il.Emit(OpCodes.Ret); }
        t.CreateType(); lib.Save(client);
    }
    static void ClientCheckTests(string temp) {
        // V1 at run time: metadata and reflection agree on every spelling, and a planted missing hook fails.
        var rows=FixtureRows();
        Check(rows.Length>12 && rows.Any(r=>r.Contains("Generic")) && rows.Any(r=>r.Contains("+Inner")),"the fixture produced rows: "+rows.Length);
        var missing=ClientBindings.Missing(rows,ThisProcess);
        var classicRows=ClientBindings.ReadRows(File.OpenRead(Path.Combine(AppContext.BaseDirectory,"plugin-source","classic-bindings.txt")));
        var shippedRows=new HashSet<string>(ClientBindings.ReadRows(File.OpenRead(Path.Combine(AppContext.BaseDirectory,"plugin-source","client-bindings.txt"))),StringComparer.Ordinal);
        Check(classicRows.All(line => {
            var fields=line.Split(new[]{'\t'},2);
            return fields.Length==2 && new[]{"mode","decoration","recipes"}.Contains(fields[0]) && shippedRows.Contains(fields[1]);
        }),"each optional binding names a shipped target and a recognized Classic feature");
        var loanerRows=ClientBindings.ReadRows(File.OpenRead(Path.Combine(AppContext.BaseDirectory,"plugin-source","loaner-bindings.txt")));
        Check(loanerRows.Length>0 && loanerRows.All(line=> {
            var fields=line.Split(new[]{'\t'},2);
            return fields.Length==2 && fields[0]=="loaner" && shippedRows.Contains(fields[1]);
        }),"each optional loaner-view binding names a shipped target");
        const string classicPicker="M\tAssembly-CSharp\tDeckPickerTrayDisplay\tOnFormatTypePickerPopupEvent\t(System.String)";
        const string sharedPicker="M\tAssembly-CSharp\tOptions\tGetFormatType\t()";
        var disabled=new List<string>();
        var absent=new ClientBindings.Client { Type=(assembly,name)=>null, Assembly=name=>false, Iterator=method=>false };
        var blockers=ClientBindings.CheckFeatures(new[]{classicPicker},absent,classicRows,(feature,reason)=>disabled.Add(feature));
        Check(blockers.Count==0 && disabled.SequenceEqual(new[]{"mode"}),"missing Classic picker disables only Classic");
        blockers=ClientBindings.CheckFeatures(new[]{classicPicker,sharedPicker},absent,classicRows,(feature,reason)=>{});
        Check(blockers.Count==1 && blockers[0].Contains("Options.GetFormatType"),"a missing shared format binding still refuses startup");
        disabled.Clear();
        blockers=ClientBindings.CheckFeatures(loanerRows.Select(line=>line.Substring(line.IndexOf('\t')+1)),absent,loanerRows,(feature,reason)=>disabled.Add(feature));
        Check(blockers.Count==0 && disabled.SequenceEqual(new[]{"loaner"}),"missing optional loaner-view bindings disable only the picker feature");
        disabled.Clear();
        blockers=ClientBindings.CheckFeatures(loanerRows.Select(line=>line.Substring(line.IndexOf('\t')+1)).Concat(new[]{sharedPicker}),absent,loanerRows,(feature,reason)=>disabled.Add(feature));
        Check(blockers.Count==1 && blockers[0].Contains("Options.GetFormatType") && disabled.SequenceEqual(new[]{"loaner"}),
            "loaner fallback does not make a missing shared format binding optional");
        Check(missing.Count==0,"metadata and reflection spell signatures alike: "+string.Join("; ",missing));
        string own=typeof(BindingFixture<>).Assembly.GetName().Name;
        foreach(var planted in new[]{
            ("M\t*\tBindingFixture`1\tNoSuchHook\t*","method"), ("F\t"+own+"\tBindingFixture`1\tNoSuchField\t*","field"), ("P\t*\tBindingFixture`1\tNoSuchProperty\t*","property"),
            ("T\t*\tNoSuch.Type\t\t","type"), ("A\tNoSuch.Assembly\t\t\t","assembly"), ("C\t*\tBindingFixture`1\t.ctor\t(System.Double)","method"),
            ("M\t*\tBindingFixture`1\tPlain\t(System.Int32)","method"), ("F\t*\tBindingFixture`1\tValue\tSystem.Int32","field"), ("E\t*\tBindingFixture`1\tPlain\t*","method"), ("not a row","unreadable") }) {
            var found=ClientBindings.Missing(rows.Concat(new[]{planted.Item1}),ThisProcess);
            Check(found.Count==1 && found[0].StartsWith(planted.Item2,StringComparison.Ordinal),"a planted missing target fails V1: "+planted.Item1+" -> "+string.Join("; ",found));
        }
        Check(ClientBindings.Missing(new[]{"E\t*\tBindingFixture`1\tIterate\t*","M\t*\tBindingFixtureChild\tPlain\t*","F\t*\tBindingFixtureChild\tValue\t*","M\t*\tBindingFixture`1\tOverload\t*"},ThisProcess).Count==0,"an iterator, inherited members and any-overload rows pass");
        string plain="M\t"+own+"\tBindingFixture`1\tPlain\tSystem.Void()";
        string missingOverload="M\t"+own+"\tBindingFixture`1\tPlain\tSystem.Void(System.Int32)";
        string missingName="M\t"+own+"\tBindingFixture`1\tGone\tSystem.Void()";
        var pairedCases=new[]{
            (plain+" | "+missingOverload,true), (missingOverload+" | "+plain,true),
            (missingOverload+" | "+missingName,false), (plain+" | malformed",false),
            (plain+" | "+plain.Replace("System.Void()","*"),false)
        };
        var fixtureMetadata=new BindingScan.Client(new[]{Path.GetDirectoryName(typeof(BindingFixture<>).Assembly.Location)});
        foreach(var (row, valid) in pairedCases) {
            Check((ClientBindings.Missing(new[]{row},ThisProcess).Count==0)==valid,"runtime checks complete signatures in either alternative: "+row);
            Check((fixtureMetadata.Problem(row)==null)==valid,"metadata checks complete signatures in either alternative: "+row);
        }
        var throwing=new ClientBindings.Client { Assembly=_=>throw new InvalidOperationException("boom"), Type=(a,n)=>throw new TypeLoadException("boom"), Iterator=_=>false };
        Check(ClientBindings.Missing(new[]{"A\tx\t\t\t","T\t*\ty\t\t"},throwing).Count==2,"a lookup that throws counts as missing");
        RejectsBecause(()=>ClientBindings.ReadRows(null),"missing","no manifest refuses");
        RejectsBecause(()=>ClientBindings.ReadRows(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("# only a comment\n"))),"empty","an empty manifest refuses");
        Check(ClientBindings.ReadRows(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("# c\nT\t*\tX\t\t\n"))).Single()=="T\t*\tX\t\t","rows skip comments");
        Check(ClientBindings.ReadRows(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("# c\r\nT\t*\tX\t\t\r\nA\tY\t\t\t\r\n"))).SequenceEqual(new[]{"T\t*\tX\t\t","A\tY\t\t\t"}),"a CRLF manifest reads the same rows");
        // V2: a planted missing pool card. Numbers and text never reach this: only presence of a record does.
        Check(ClientBindings.MissingCards(new[]{"A","B","A"},id=>id!="A").Single()=="A" && ClientBindings.MissingCards(new[]{"A"},_=>true).Count==0,"a pool card with no client record is missing, once");
        string many=ClientBindings.Summary("cards",new[]{"A","B","C","D","E","F"});
        Check(many.StartsWith("6 cards missing: A, B, C, D, E",StringComparison.Ordinal) && many.EndsWith("and more",StringComparison.Ordinal),"a block names a count and the first few");
        // The real registrations against the rows. Compiler-made iterator classes count as their method.
        var iterator=typeof(BindingFixture<>).GetNestedTypes(BindingFlags.NonPublic).Single(t=>t.Name.StartsWith("<Iterate>",StringComparison.Ordinal));
        var none=new MethodBase[0];
        var covered=ClientBindings.Uncovered(new MethodBase[]{typeof(BindingFixture<>).GetMethod("Plain"),typeof(BindingFixture<>).GetProperty("Property").GetGetMethod(true),iterator.GetMethod("MoveNext",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public),typeof(string).GetMethod("Trim",Type.EmptyTypes),typeof(Console).GetMethod("SetOut")},
            new[]{"M\t*\tBindingFixture`1\tPlain\t*","P\t*\tBindingFixture`1\tProperty\t*","E\t*\tBindingFixture`1\tIterate\t*"},none);
        Check(covered.Count==0,"named patches are covered, and the runtime's own patched methods are not the client's: "+string.Join(";",covered));
        Check(ClientBindings.Uncovered(new MethodBase[]{typeof(BindingFixture<>).GetMethod("Plain")},new[]{"M\t*\tBindingFixture`1\tOther\t*"},none).Single()=="BindingFixture`1.Plain","a patch no row names is reported");
        var observed=typeof(BindingFixture<>).GetMethod("Plain");
        Check(ClientBindings.Uncovered(new MethodBase[]{observed},new string[0],new[]{(MethodBase)observed}).Count==0,"an observe-only filter patch is not required");
        // Only a method nothing but the lab owner patches is excused. A shared patch with no row stays a gap, alone or beside a lab patch.
        Func<string[],bool> labOnlyFor=owners=>ClientBindings.LabOnly(new MethodBase[]{observed},method=>owners).Count==1;
        Check(labOnlyFor(new[]{ClientBindings.LabOwner}),"a patch only the lab owner makes is lab-only");
        Check(!labOnlyFor(new[]{ClientBindings.LabOwner,"solostone.plugin.patches"}) && !labOnlyFor(new[]{"solostone.plugin.patches"}),"a target shared code patches stays required");
        Check(!labOnlyFor(new string[0]) && !labOnlyFor(null),"no owner information stays required");
        Check(ClientBindings.Uncovered(new MethodBase[]{observed},new string[0],ClientBindings.LabOnly(new MethodBase[]{observed},method=>new[]{ClientBindings.LabOwner,"solostone.plugin.patches"})).Single()=="BindingFixture`1.Plain","a shared patch beside a lab patch is still reported");
        foreach(string name in new[]{"mscorlib","System","System.Core","netstandard","Mono.Security","MonoMod.Utils","BepInEx","0Harmony","SabberStoneCore","HSNativeUIProbe"}) Check(!ClientBindings.IsClientAssembly(name),"not the client's: "+name);
        foreach(string name in new[]{"Assembly-CSharp","blizzard.bgsclient","UnityEngine.CoreModule","Blizzard.T5.Core"}) Check(ClientBindings.IsClientAssembly(name),"the client's: "+name);

        // The launcher's reason for exit 42 comes from this launch's report only.
        string reports=Path.Combine(temp,"check-reports"); Directory.CreateDirectory(reports);
        string run=Guid.NewGuid().ToString("D");
        Check(ClientCheckFile.BlockDetail(reports,run)==null,"no report, no reason");
        Check(!ClientCheckFile.Holding(reports,run),"no report, no hold");
        ClientCheckReport.Write(reports,run,ClientCheckReport.Held,"cards",null); Check(ClientCheckFile.BlockDetail(reports,run)==null,"a held launch is not a block");
        Check(ClientCheckFile.Holding(reports,run) && !ClientCheckFile.Holding(reports,Guid.NewGuid().ToString("D")),"this launch's hold keeps the launcher waiting");
        Check(Health.ChecksWaitSeconds>ClientCheckReport.CardWaitSeconds,"the launcher outwaits the plugin's own card limit, so the plugin reports a stuck load itself");
        ClientCheckReport.Write(reports,run,ClientCheckReport.Refused,"cards","3 cards\nmissing"); Check(ClientCheckFile.BlockDetail(reports,run)=="3 cards missing","a refused report gives its detail on one line");
        Check(!ClientCheckFile.Holding(reports,run),"a refused launch is no longer held");
        ClientCheckReport.Write(reports,run,ClientCheckReport.Refused,"native card audit","Effective native card tag mismatch: DINO_410:referenced:TAUNT");
        Check(ClientCheckFile.BlockDetail(reports,run).Contains("DINO_410:referenced:TAUNT") && Health.ExitHooks==42,"audit refusal reaches launcher with card and field");
        ClientCheckReport.Write(reports,run,ClientCheckReport.Released,"cards",null); Check(!ClientCheckFile.Holding(reports,run) && ClientCheckFile.BlockDetail(reports,run)==null,"a released launch is neither");
        Check(ClientCheckFile.BlockDetail(reports,Guid.NewGuid().ToString("D"))==null,"another launch's report says nothing");
        Check(ClientCheckFile.FileName==ClientCheckReport.FileName,"plugin and launcher agree on the file");
        Check(Messages.ClientBlocked("3 cards missing").Contains("3 cards missing") && Messages.ClientBlocked(null).Contains("saves were not changed"),"exit 42 tells the player what and that saves are safe");
        Check(Health.Classify(false,false,ClientChecks42)==HealthOutcome.Failed,"a blocked release holds and restores, like any hook failure");

        // The gate node: a target not covered fails.
        EnumValueTests(temp);
        string dir=Path.Combine(temp,"binder"), client; string plugin=CraftBinder(dir,false,out client);
        PatchBodyTests(temp);
        var full=new BindingScan.Client(new[]{Path.GetDirectoryName(client)});
        string extra=Path.Combine(dir,"extra.txt"), manifest=Path.Combine(dir,"manifest.txt"), references=Path.Combine(dir,"references");
        var scan=BindingScan.Build(new[]{plugin},full,extra);
        Check(scan.Failures.Count==0,"a clean plugin passes: "+string.Join("; ",scan.Failures));
        Check(scan.Rows.Contains("M\tClient.Game\tGame.Target\tDirect\t*"),"a constant target is a row");
        Check(scan.Rows.Contains("M\tClient.Game\tGame.Target\tViaHelper\t*"),"a target through a helper is a row, which a source scan of the helper would not show");
        Check(BindingScan.Build(new[]{plugin},StrippedClient(dir,client,"Direct"),extra).Failures.Any(f=>f.Contains("ViaHelper")),"a target the client DLLs lack fails the build");
        // An iterator row means what HarmonyX needs, not only that the method exists. Lane 1 blocked on the real client when it meant less.
        var fixtureClient=new BindingScan.Client(new[]{Path.GetDirectoryName(typeof(BindingFixture<>).Assembly.Location)});
        Check(fixtureClient.Problem("E\t"+own+"\tBindingFixture`1\tIterate\t*")==null,"a real iterator is an iterator row");
        Check(fixtureClient.Problem("E\t"+own+"\tBindingFixture`1\tPlain\t*")!=null && fixtureClient.Problem("M\t"+own+"\tBindingFixture`1\tPlain\t*")==null,"a plain method exists, and is not an iterator row");
        string referenceDll=FindReferenceDll();
        if(referenceDll==null) Skip("real iterator rows: references/game is not present");
        else {
            var real=new BindingScan.Client(new[]{Path.GetDirectoryName(referenceDll)});
            Check(real.Problem("E\tAssembly-CSharp\tDeckTrayDeckListContent\tCreateTraySections\t*")!=null,"CreateTraySections makes a closure, not an iterator: the row that blocked lane 1 fails here");
            Check(real.Problem("M\tAssembly-CSharp\tDeckTrayDeckListContent\tCreateTraySections\t*")==null,"and it exists as the plain method the plugin patches");
            foreach(var iterator2 in new[]{"DeckTrayDeckListContent\tDeleteDeckAnimation","PackOpeningDirector\tNewHighlightsReadyImpl","ShopBrowser\tLoadSectionsCoroutine"})
                Check(real.Problem("E\tAssembly-CSharp\t"+iterator2+"\t*")==null,"a real client iterator passes: "+iterator2);
            // Every iterator and enum-value row V1 ships must hold on the tested client's own DLL.
            string shipped=Path.Combine(AppContext.BaseDirectory,"plugin-source","client-bindings.txt");
            foreach(string row in File.ReadAllLines(shipped).Where(l=>l.StartsWith("E\t",StringComparison.Ordinal)))
                Check(row.Split('\t')[1]=="*" || real.Problem(row)==null,"shipped iterator row holds on the tested client: "+row);
            var shippedEnums=File.ReadAllLines(shipped).Where(l=>l.StartsWith("V\t",StringComparison.Ordinal)).ToArray();
            Check(shippedEnums.Length>0,"shipped manifest contains V enum value rows");
            foreach(string row in shippedEnums.Where(r=>!OperatingSystem.IsMacOS() || !r.Contains("\tPowerSource\t",StringComparison.Ordinal)))
                Check(row.Split('\t')[1]=="*" || real.Problem(row)==null,"shipped enum value row holds on the tested client: "+row);
        }
        Check(scan.Rows.Contains("M\tClient.Game\tGame.Target\tLoopFirst\t*") && scan.Rows.Contains("M\tClient.Game\tGame.Target\tLoopSecond\t*"),"foreach over a literal array covers every element");
        Check(scan.Rows.Contains("M\t*\tAbsent.Type\tMember\t*"),"a target outside the DLLs here is not dropped: V1 checks it on the real client");
        string unknown=CraftBinder(Path.Combine(temp,"binder2"),true,out string client2);
        var clientTwo=new BindingScan.Client(new[]{Path.GetDirectoryName(client2)});
        string extra2=Path.Combine(temp,"binder2","extra.txt");
        var site=BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Single(f=>f.Contains("FromElsewhere"));
        Check(site.Contains("not covered"),"a patch whose target the IL does not show is not covered: "+site);
        string siteLine=site.Substring(site.IndexOf(": ",StringComparison.Ordinal)+2);
        File.WriteAllText(extra2,"row M Game.Target Direct # fixture\nsite "+siteLine+" # reached by a table\n");
        Check(BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Count==0,"naming the site and its targets covers it");
        File.WriteAllText(extra2,"site "+siteLine+" no reason\n");
        Check(BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Any(f=>f.Contains("without a reason")),"an extra line needs a reason");
        File.WriteAllText(extra2,"site "+siteLine+" # x\nsite Gone.Method | Patch | y # stale\n");
        Check(BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Any(f=>f.Contains("stale site")),"a stale site fails, so the list cannot rot");
        File.WriteAllText(extra2,"site "+siteLine+" # x\nrow M Game.Target NoSuchMethod # wrong\n");
        Check(BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Any(f=>f.Contains("NoSuchMethod")),"a wrong row fails against the client DLLs");
        File.WriteAllText(extra2,"skip Binder.FromElsewhere # tolerates a miss\n");
        Check(BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Count==0,"code that tolerates a miss can be skipped, with a reason");
        File.WriteAllText(extra2,"skip Binder.FromElsewhere # tolerates a miss\nskip Gone.Method # stale\n");
        Check(BindingScan.Build(new[]{unknown},clientTwo,extra2).Failures.Any(f=>f.Contains("stale skip") && f.Contains("Gone.Method")),"a stale skip fails, so it cannot hide a later binding");
        // A row only dead code binds would block a player over nothing, and a test hook left in a public build is exactly that.
        string reachClient, reachExtra=Path.Combine(temp,"reach-extra.txt");
        string clean=CraftReach(Path.Combine(temp,"reach-clean"),false,out reachClient);
        var reachClean=BindingScan.Build(new[]{clean},new BindingScan.Client(new[]{Path.GetDirectoryName(reachClient)}),reachExtra);
        Check(reachClean.Failures.Count==0,"a named patch, a patch named through a helper and a component's messages are live: "+string.Join("; ",reachClean.Failures));
        Check(reachClean.Rows.Contains("M\tClient.Game\tGame.Target\tDirect\t*") && reachClean.Rows.Contains("M\tClient.Game\tGame.Target\tLoopFirst\t*") && reachClean.Rows.Contains("M\tClient.Game\tGame.Target\tLoopSecond\t*"),"live code keeps its rows");
        string dead=CraftReach(Path.Combine(temp,"reach-dead"),true,out reachClient);
        var reachDead=BindingScan.Build(new[]{dead},new BindingScan.Client(new[]{Path.GetDirectoryName(reachClient)}),reachExtra);
        Check(reachDead.Failures.Any(f=>f.Contains("cannot reach binds this row") && f.Contains("ViaHelper") && f.Contains("Orphan.OrphanRun")),"a row only dead code binds fails, names the code, and a string of the same name does not excuse it: "+string.Join("; ",reachDead.Failures));
        Check(reachDead.DeadMethods.Any(m=>m.StartsWith("Orphan.OrphanRun",StringComparison.Ordinal)),"the dead method is listed");
        Check(reachClean.LiveMethods.Contains("Hooks.PrefixBuilt") && reachClean.LiveMethods.Contains("Comp.get_Saved"),"a method installed by a built name and a serializer's accessor are not called dead");
        var reachUnread=BindingScan.Build(new[]{CraftReach(Path.Combine(temp,"reach-unread"),false,out reachClient,unreadLookup:true)},new BindingScan.Client(new[]{Path.GetDirectoryName(reachClient)}),reachExtra);
        Check(reachUnread.Failures.Any(f=>f.Contains("nothing reads") && f.Contains("Lookups.Held")) && !reachUnread.Failures.Any(f=>f.Contains("Lookups.ReadOne")),"a lookup in a static nothing reads fails, and one something reads does not: "+string.Join("; ",reachUnread.Failures));
        var reachShop=BindingScan.Build(new[]{CraftReach(Path.Combine(temp,"reach-shop"),false,out reachClient,shopTable:true)},new BindingScan.Client(new[]{Path.GetDirectoryName(reachClient)}),reachExtra);
        Check(reachShop.Failures.Any(f=>f.Contains("cannot reach binds this row") && f.Contains("ViaHelper")) && !reachShop.Failures.Any(f=>f.Contains("LoopFirst")),"a ui table row no string names is dead, and a named one is not: "+string.Join("; ",reachShop.Failures));
        string reachExtraRows=Path.Combine(temp,"reach-extra-rows.txt"); File.WriteAllText(reachExtraRows,"row M Game.Target Direct # named by live code\nrow M Game.Target ViaHelper # its reader has gone\n");
        var reachStale=BindingScan.Build(new[]{clean},new BindingScan.Client(new[]{Path.GetDirectoryName(reachClient)}),reachExtraRows);
        Check(reachStale.Failures.Any(f=>f.Contains("no string in live code") && f.Contains("ViaHelper")) && !reachStale.Failures.Any(f=>f.Contains("Direct")),"an extra row no live string names fails, and a named one does not: "+string.Join("; ",reachStale.Failures));
        // The node itself: the committed manifest must equal the plugin.
        string game=Path.Combine(references,"game"); Directory.CreateDirectory(game); File.Copy(client,Path.Combine(game,"Client.Game.dll"),true);
        Func<bool,int> node=write=>BindingScan.Run(new[]{"--references",references,"--manifest",manifest,"--extra",extra,plugin}.Concat(write?new[]{"--write"}:new string[0]).ToArray());
        Check(node(false)==1,"no manifest fails the node");
        Check(node(true)==0 && node(false)==0,"--write then check passes");
        string good=File.ReadAllText(manifest);
        File.WriteAllText(manifest,good.Replace("M\tClient.Game\tGame.Target\tViaHelper\t*\n","")); Check(node(false)==1,"a target missing from the manifest fails the node");
        File.WriteAllText(manifest,good+"M\tClient.Game\tGame.Target\tGone\t*\n"); Check(node(false)==1,"a stale manifest row fails the node");
        File.WriteAllText(manifest,good);

        // The order that makes the hold real. Source checks, because Awake only runs on a client.
        string probe=PluginSource("OfflineProbe.cs");
        int engage=probe.IndexOf("SaveHold.Engage()",StringComparison.Ordinal), held=probe.IndexOf("ResolveHeldLaunch(",StringComparison.Ordinal), bindings=probe.IndexOf("ClientChecks.CheckBindings(",StringComparison.Ordinal), hooks=probe.IndexOf("new Harmony(",StringComparison.Ordinal);
        Check(engage>=0 && engage<held && held<bindings && bindings<hooks,"Awake: hold, then the save-free launch, then V1, then the first hook");
        Check(!probe.Substring(0,probe.IndexOf("private void TickSaveHold",StringComparison.Ordinal)).Contains("OfflineGuard.SeedProfileIfMissing"),"Awake seeds nothing");
        int release=probe.IndexOf("SaveHold.Release()",StringComparison.Ordinal), step=probe.IndexOf("ClientChecks.Step step =",StringComparison.Ordinal);
        Check(step>=0 && step<release && release<probe.IndexOf("InstallerRuntime.Prepare(launch.ResolveSaves)",StringComparison.Ordinal) && release<probe.IndexOf("ClientBridge.OpenSaves()",StringComparison.Ordinal),"the hold is released only after V2, and saves resolve only after that");
        string bridge=PluginSource("ClientBridge.cs");
        string initialize=bridge.Substring(bridge.IndexOf("public static void Initialize(",StringComparison.Ordinal));
        initialize=initialize.Substring(0,initialize.IndexOf("internal static void OpenSaves()",StringComparison.Ordinal));
        Check(!initialize.Contains("BindStartupPath") && Regex.Matches(initialize,@"\bOpenSaves\(").Count==1 && Regex.IsMatch(initialize,@"#if STANDARD_PROOF\s+InstallNpcWorld\(\);\s+OpenSaves\(\);"),"ClientBridge.Initialize binds nothing, except a candidate's fixed snapshot");
        string results=PluginSource("NativeResultsUI.cs");
        Check(Regex.IsMatch(results,@"BlockNetCacheRequest\(method\.Name\)\)\s+harmony\.Patch\(method, prefix: new HarmonyMethod\(typeof\(NativeResultsUI\), nameof\(BeforeCacheRequest\)\) \{ priority = Priority\.First \}\);\s+//[^\n]*\n\s+else ClientChecks\.NoteSelfAdapting\(method\);"),"only the observing patches are optional: a blocked NetCache request stays required");
        foreach(string blocked in new[]{"RegisterScreenEndOfGame","RequestNetCacheObject","NetCacheReload_Internal"}) Check(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"plugin-source","client-bindings.txt")).Contains("M\tAssembly-CSharp\tNetCache\t"+blocked+"\t"),"a blocked NetCache request is a V1 row: "+blocked);
        string checks=PluginSource("ClientChecks.cs");
        Check(Regex.IsMatch(checks,@"#if !SOLOSTONE_INSTALLER \|\| SOLOSTONE_TEST_HOOKS\s+string path=?\s*=?\s*Path\.Combine\(reportsFolder, ""client-check-plant\.txt""\)"),"the plant file is compiled out of a release");
        // The manifest comes from the public build, so a lab build's own patches have no row. They must run on the lab owner, or the lab's coverage check fails on them.
        string manifestRows=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"plugin-source","client-bindings.txt"));
        foreach(string labPatch in new[]{"DeckTrayDeckListContent\tUpdateDragToReorder","DialogManager\tHandleKeyboardInput","AlertPopup\tHandleKeyboardInput","InputManager\tUpdate","InputManager\tSetDragging","InputCollection\tGetMouseButtonDown","NetCache\tm_cacheRequests"}) Check(!manifestRows.Contains("\t"+labPatch+"\t"),"a lab-only patch is not a row, so no player can be blocked over it: "+labPatch);
        foreach(Match region in Regex.Matches(probe,@"#if !SOLOSTONE_RELEASE\b.*?#endif",RegexOptions.Singleline)) Check(!Regex.IsMatch(region.Value,@"\bharmony\b"),"lab-only code registers on the lab owner, not the shared one: "+Regex.Match(region.Value,@"[^\n]*\bharmony\b[^\n]*").Value.Trim());
        string installerRuntime=Source("InstallerRuntime.cs");
        Check(!Regex.IsMatch(installerRuntime,@"\b37\.\d") && Regex.IsMatch(installerRuntime,@"CompiledMajor=37;"),"the plugin pins the major only: no minor, patch or build");
    }
    static void EnumValueTests(string temp) {
        string own=typeof(BindingFixtureEnum).Assembly.GetName().Name;
        var metadata=new BindingScan.Client(new[]{Path.GetDirectoryName(typeof(BindingFixtureEnum).Assembly.Location)});
        foreach(string valid in new[]{
            "V\t"+own+"\tBindingFixtureEnum\tNeg\t-2",
            "V\t"+own+"\tBindingFixtureEnum\tZero\t0",
            "V\t"+own+"\tBindingFixtureEnum\tAlpha\t5",
            "V\t"+own+"\tBindingFixtureChild+NestedMode\tInvalid\t-1",
            "V\t"+own+"\tBindingFixtureChild+NestedMode\tReady\t7",
            "V\t"+own+"\tBindingFixtureChild+BigFlags\tMax\t18446744073709551615"
        }) {
            Check(ClientBindings.Missing(new[]{valid},ThisProcess).Count==0,"runtime V row passes: "+valid);
            Check(metadata.Problem(valid)==null,"metadata V row passes: "+valid);
        }
        // Shifted value reports the exact mismatch in both runtime V1 and offline metadata check.
        string shifted="V\t"+own+"\tBindingFixtureEnum\tAlpha\t6";
        var runtimeMismatch=ClientBindings.Missing(new[]{shifted},ThisProcess);
        Check(runtimeMismatch.Count==1 && runtimeMismatch[0].Contains("BindingFixtureEnum.Alpha=6") && runtimeMismatch[0].Contains("client has 5"),
            "runtime V row reports exact shifted value: "+string.Join("; ",runtimeMismatch));
        string metaMismatch=metadata.Problem(shifted);
        Check(metaMismatch!=null && metaMismatch.Contains("BindingFixtureEnum.Alpha=6") && metaMismatch.Contains("client has 5"),
            "metadata V row reports exact shifted value: "+metaMismatch);
        foreach(string bad in new[]{
            "V\t"+own+"\tBindingFixtureEnum\tNoSuch\t5",
            "V\t"+own+"\tNoSuch.Enum\tAlpha\t5",
            "V\t"+own+"\tBindingFixtureChild\tReady\t7",
            "V\t"+own+"\tBindingFixtureEnum\tAlpha\t*",
            "V\t"+own+"\tBindingFixtureEnum\tAlpha\tnotanumber",
            "V\t"+own+"\tBindingFixtureEnum\t\t5",
            "V\t"+own+"\tBindingFixtureEnum\tAlpha\t5 | V\t"+own+"\tBindingFixtureEnum\tAlpha\t6"
        }) {
            Check(ClientBindings.Missing(new[]{bad},ThisProcess).Count==1,"runtime rejects invalid/missing V row: "+bad);
            Check(metadata.Problem(bad)!=null,"metadata rejects invalid/missing V row: "+bad);
        }
        // CheckFeatures: optional V row disables only its feature; required V row still refuses startup.
        var disabled=new List<string>();
        var blockers=ClientBindings.CheckFeatures(new[]{shifted},ThisProcess,new[]{"loaner\t"+shifted},(f,r)=>disabled.Add(f));
        Check(blockers.Count==0 && disabled.SequenceEqual(new[]{"loaner"}),"shifted optional V row disables only its feature");
        disabled.Clear();
        blockers=ClientBindings.CheckFeatures(new[]{shifted},ThisProcess,new string[0],(f,r)=>disabled.Add(f));
        Check(blockers.Count==1 && blockers[0].Contains("client has 5"),"shifted required V row refuses startup");
        // Finding #1: Classic enum V rows are optional (mode) so missing/shifted Classic disables Classic without blocking Standard.
        string classicManifest=Path.Combine(AppContext.BaseDirectory,"plugin-source","classic-bindings.txt");
        if(File.Exists(classicManifest)) {
            var classicRows=ClientBindings.ReadRows(File.OpenRead(classicManifest));
            foreach(string cRow in new[]{
                "V\tAssembly-CSharp\tTAG_CARD_SET\tVANILLA\t1646",
                "V\tAssembly-CSharp\tVisualsFormatType\tVFT_CLASSIC\t3",
                "V\tblizzard.bgsclient\tPegasusShared.FormatType\tFT_CLASSIC\t3"
            }) {
                Check(classicRows.Any(r=>r=="mode\t"+cRow),"classic-bindings.txt classifies Classic enum row as mode: "+cRow);
                disabled.Clear();
                blockers=ClientBindings.CheckFeatures(new[]{cRow},ThisProcess,classicRows,(f,r)=>disabled.Add(f));
                Check(blockers.Count==0 && disabled.SequenceEqual(new[]{"mode"}),"missing Classic enum disables only mode: "+cRow);
            }
            string shiftedClassic="V\t"+own+"\tBindingFixtureEnum\tAlpha\t6";
            disabled.Clear();
            blockers=ClientBindings.CheckFeatures(new[]{shiftedClassic},ThisProcess,new[]{"mode\t"+shiftedClassic},(f,r)=>disabled.Add(f));
            Check(blockers.Count==0 && disabled.SequenceEqual(new[]{"mode"}),"shifted Classic enum disables only mode while Standard proceeds");
        }
        // Finding #10: macOS PowerSource filtering matches ClientChecks.cs so a Mac client without PowerSource passes.
        string[] macRows={ "V\tAssembly-CSharp\tPowerSource\tACPower\t1", "V\t"+own+"\tBindingFixtureEnum\tAlpha\t5" };
        var macChecked=macRows.Where(r=>!r.Contains("\tPowerSource\t",StringComparison.Ordinal)).ToArray();
        Check(macChecked.Length==1 && ClientBindings.Missing(macChecked,ThisProcess).Count==0,"macOS PowerSource filter skips PowerSource V rows and keeps other V rows");

        // BindingScan IL enum extraction: direct call, negative return, ternary merge, flags bitmask/combined, dense range switches (offset & zero-based),
        // box, starg, conv.* conversions, CFG diamond/loop local merges, alias disambiguation, out-param zero writes, unresolved value rejection, and drift detection.
        string dir=Path.Combine(temp,"enum-scan"); Directory.CreateDirectory(dir);
        string clientDir=Path.Combine(dir,"client"), driftedDir=Path.Combine(dir,"drifted"), dupDir=Path.Combine(dir,"dup");
        Directory.CreateDirectory(clientDir); Directory.CreateDirectory(driftedDir); Directory.CreateDirectory(dupDir);
        string clientDll=Path.Combine(clientDir,"Client.Enums.dll"), driftedDll=Path.Combine(driftedDir,"Client.Enums.dll");
        Action<string,int,bool,bool> saveClient=(path,draftValue,includeColor,includeSolidColor)=>{
            var lib=new PersistedAssemblyBuilder(new AssemblyName("Client.Enums"),typeof(object).Assembly);
            var mod=lib.DefineDynamicModule("m");
            var mode=mod.DefineEnum("Game.Mode",TypeAttributes.Public,typeof(int));
            mode.DefineLiteral("Invalid",-1); mode.DefineLiteral("Hub",3); mode.DefineLiteral("Draft",draftValue); mode.DefineLiteral("Adventure",13);
            var modeType=mode.CreateType();
            var flags=mod.DefineEnum("Game.Flags",TypeAttributes.Public,typeof(int));
            flags.SetCustomAttribute(new CustomAttributeBuilder(typeof(FlagsAttribute).GetConstructor(Type.EmptyTypes),Array.Empty<object>()));
            flags.DefineLiteral("None",0); flags.DefineLiteral("A",1); flags.DefineLiteral("B",2); flags.DefineLiteral("C",8);
            var flagsType=flags.CreateType();
            var state=mod.DefineEnum("Game.State",TypeAttributes.Public,typeof(int));
            state.DefineLiteral("S0",0); state.DefineLiteral("S1",1); state.DefineLiteral("S2",2); state.DefineLiteral("S3",3); state.DefineLiteral("S4",4);
            var stateType=state.CreateType();
            var boxEnum=mod.DefineEnum("Game.Box",TypeAttributes.Public,typeof(int));
            boxEnum.DefineLiteral("Zero",0); boxEnum.DefineLiteral("One",1);
            var boxType=boxEnum.CreateType();
            var clear=mod.DefineEnum("Game.Clear",TypeAttributes.Public,typeof(int));
            if(includeColor) clear.DefineLiteral("Color",2);
            if(includeSolidColor) clear.DefineLiteral("SolidColor",2);
            var clearType=clear.CreateType();
            var wide=mod.DefineEnum("Game.Wide",TypeAttributes.Public,typeof(ulong));
            wide.DefineLiteral("Max32",4294967295UL); wide.DefineLiteral("AllBits",ulong.MaxValue);
            var wideType=wide.CreateType();
            var host=mod.DefineType("Game.Host",TypeAttributes.Public);
            host.DefineMethod("TakeMode",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{modeType}).GetILGenerator().Emit(OpCodes.Ret);
            host.DefineMethod("TakeFlags",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{flagsType}).GetILGenerator().Emit(OpCodes.Ret);
            host.DefineMethod("TakeClear",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{clearType}).GetILGenerator().Emit(OpCodes.Ret);
            host.DefineMethod("TakeWide",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{wideType}).GetILGenerator().Emit(OpCodes.Ret);
            host.DefineMethod("TakeObject",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(object)}).GetILGenerator().Emit(OpCodes.Ret);
            host.CreateType();
            lib.Save(path);
        };
        saveClient(clientDll,10,true,true);
        saveClient(driftedDll,11,true,true);
        var loaded=AssemblyLoadContextFor(clientDll);
        Type gMode=loaded.GetType("Game.Mode"), gFlags=loaded.GetType("Game.Flags"), gState=loaded.GetType("Game.State"),
            gBox=loaded.GetType("Game.Box"), gClear=loaded.GetType("Game.Clear"), gWide=loaded.GetType("Game.Wide");
        MethodInfo takeMode=loaded.GetType("Game.Host").GetMethod("TakeMode"),
            takeFlags=loaded.GetType("Game.Host").GetMethod("TakeFlags"),
            takeClear=loaded.GetType("Game.Host").GetMethod("TakeClear"),
            takeWide=loaded.GetType("Game.Host").GetMethod("TakeWide"),
            takeObj=loaded.GetType("Game.Host").GetMethod("TakeObject");
        var pluginAsm=new PersistedAssemblyBuilder(new AssemblyName("EnumPlugin"),typeof(object).Assembly);
        var pmod=pluginAsm.DefineDynamicModule("m");
        var ptype=pmod.DefineType("Plugin",TypeAttributes.Public);
        // Direct arg + ternary merge + box + alias + folded flags (A|B=3) + conv.u8 zero-extend (-1 -> 4294967295)
        var run=ptype.DefineMethod("Run",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(bool)});
        var ril=run.GetILGenerator();
        ril.Emit(OpCodes.Ldc_I4,10); ril.Emit(OpCodes.Call,takeMode); // Game.Mode.Draft = 10
        var lAdv=ril.DefineLabel(); var lMerge=ril.DefineLabel();
        ril.Emit(OpCodes.Ldarg_0); ril.Emit(OpCodes.Brtrue_S,lAdv);
        ril.Emit(OpCodes.Ldc_I4_3); ril.Emit(OpCodes.Br_S,lMerge); // Game.Mode.Hub = 3
        ril.MarkLabel(lAdv); ril.Emit(OpCodes.Ldc_I4,13); // Game.Mode.Adventure = 13
        ril.MarkLabel(lMerge); ril.Emit(OpCodes.Call,takeMode);
        ril.Emit(OpCodes.Ldc_I4_1); ril.Emit(OpCodes.Box,gBox); ril.Emit(OpCodes.Call,takeObj); // Game.Box.One = 1
        ril.Emit(OpCodes.Ldc_I4_2); ril.Emit(OpCodes.Call,takeClear); // Game.Clear.SolidColor = 2 (alias of Color)
        ril.Emit(OpCodes.Ldc_I4_3); ril.Emit(OpCodes.Call,takeFlags); // Game.Flags A|B = 3
        ril.Emit(OpCodes.Ldc_I4_M1); ril.Emit(OpCodes.Conv_U8); ril.Emit(OpCodes.Call,takeWide); // 4294967295UL (zero-extended)
        ril.Emit(OpCodes.Ret);
        // Negative enum return
        var retNeg=ptype.DefineMethod("NegMode",MethodAttributes.Public|MethodAttributes.Static,gMode,Type.EmptyTypes).GetILGenerator();
        retNeg.Emit(OpCodes.Ldc_I4_M1); retNeg.Emit(OpCodes.Ret);
        // Bitwise flags &
        var hasC=ptype.DefineMethod("HasC",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gFlags}).GetILGenerator();
        hasC.Emit(OpCodes.Ldarg_0); hasC.Emit(OpCodes.Ldc_I4_8); hasC.Emit(OpCodes.And); hasC.Emit(OpCodes.Ldc_I4_0); hasC.Emit(OpCodes.Cgt_Un); hasC.Emit(OpCodes.Ret);
        // Contiguous range switch: (uint)(state - 1) <= 2 -> S1, S2, S3
        var inRange=ptype.DefineMethod("InRange",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gState}).GetILGenerator();
        var lTrue=inRange.DefineLabel();
        inRange.Emit(OpCodes.Ldarg_0); inRange.Emit(OpCodes.Ldc_I4_1); inRange.Emit(OpCodes.Sub); inRange.Emit(OpCodes.Ldc_I4_2); inRange.Emit(OpCodes.Ble_Un_S,lTrue);
        inRange.Emit(OpCodes.Ldc_I4_0); inRange.Emit(OpCodes.Ret);
        inRange.MarkLabel(lTrue); inRange.Emit(OpCodes.Ldc_I4_1); inRange.Emit(OpCodes.Ret);
        // Zero-based dense range switch: (uint)state <= 2 -> S0, S1, S2
        var zeroRange=ptype.DefineMethod("ZeroRange",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gState}).GetILGenerator();
        var lzTrue=zeroRange.DefineLabel();
        zeroRange.Emit(OpCodes.Ldarg_0); zeroRange.Emit(OpCodes.Ldc_I4_2); zeroRange.Emit(OpCodes.Ble_Un_S,lzTrue);
        zeroRange.Emit(OpCodes.Ldc_I4_0); zeroRange.Emit(OpCodes.Ret);
        zeroRange.MarkLabel(lzTrue); zeroRange.Emit(OpCodes.Ldc_I4_1); zeroRange.Emit(OpCodes.Ret);
        // Diamond branch merging an int local before calling TakeMode (Finding #6)
        var diamond=ptype.DefineMethod("Diamond",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(bool)});
        var dil=diamond.GetILGenerator();
        var dLocal=dil.DeclareLocal(typeof(int));
        var dElse=dil.DefineLabel(); var dJoin=dil.DefineLabel();
        dil.Emit(OpCodes.Ldarg_0); dil.Emit(OpCodes.Brfalse_S,dElse);
        dil.Emit(OpCodes.Ldc_I4_3); dil.Emit(OpCodes.Stloc,dLocal); dil.Emit(OpCodes.Br_S,dJoin);
        dil.MarkLabel(dElse); dil.Emit(OpCodes.Ldc_I4,13); dil.Emit(OpCodes.Stloc,dLocal);
        dil.MarkLabel(dJoin); dil.Emit(OpCodes.Ldloc,dLocal); dil.Emit(OpCodes.Call,takeMode); dil.Emit(OpCodes.Ret);
        // starg writes constant to enum parameter (Finding #9)
        var stargM=ptype.DefineMethod("StoreArg",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{gMode});
        var sil=stargM.GetILGenerator();
        sil.Emit(OpCodes.Ldc_I4_3); sil.Emit(OpCodes.Starg_S,(byte)0); sil.Emit(OpCodes.Ret);
        // out param intentional zero write MUST record Game.Box.Zero=0 unless exempted (Finding #9)
        var outRealZero=ptype.DefineMethod("TryBoxReal",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gBox.MakeByRefType()});
        outRealZero.DefineParameter(1,ParameterAttributes.Out,"value");
        var oril=outRealZero.GetILGenerator();
        oril.Emit(OpCodes.Ldarg_0); oril.Emit(OpCodes.Ldc_I4_0); oril.Emit(OpCodes.Stind_I4); oril.Emit(OpCodes.Ldc_I4_1); oril.Emit(OpCodes.Ret);
        // out param exempted default(Game.Box) must NOT emit Game.Box.Zero=0
        var outDefault=ptype.DefineMethod("TryBox",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gBox.MakeByRefType()});
        outDefault.DefineParameter(1,ParameterAttributes.Out,"value");
        var oil=outDefault.GetILGenerator();
        oil.Emit(OpCodes.Ldarg_0); oil.Emit(OpCodes.Ldc_I4_0); oil.Emit(OpCodes.Stind_I4); oil.Emit(OpCodes.Ldc_I4_0); oil.Emit(OpCodes.Ret);
        ptype.CreateType();
        string pluginDll=Path.Combine(dir,"enum-plugin.dll"); pluginAsm.Save(pluginDll);

        string extraFile=Path.Combine(dir,"extra.txt");
        // Finding #2: without alias directive, ambiguous Game.Clear=2 must FAIL Build.
        File.WriteAllText(extraFile,"skip-out-zero Plugin.TryBox # returns false with default(Game.Box)\n");
        var clientMeta=new BindingScan.Client(new[]{clientDir});
        var ambig=BindingScan.Build(new[]{pluginDll},clientMeta,extraFile);
        Check(ambig.Failures.Any(f=>f.Contains("ambiguous enum alias") && f.Contains("Game.Clear=2") && f.Contains("Color") && f.Contains("SolidColor")),
            "ambiguous enum alias fails Build until disambiguated: "+string.Join("; ",ambig.Failures));

        // With alias directive pinning SolidColor + skip-out-zero on TryBox, Build succeeds cleanly.
        File.WriteAllText(extraFile,"alias Game.Clear 2 SolidColor # source uses SolidColor\nskip-out-zero Plugin.TryBox # returns false with default(Game.Box)\n");
        var built=BindingScan.Build(new[]{pluginDll},clientMeta,extraFile);
        Check(built.Failures.Count==0,"enum scan passes on matching client: "+string.Join("; ",built.Failures));
        foreach(string expected in new[]{
            "V\tClient.Enums\tGame.Mode\tInvalid\t-1",
            "V\tClient.Enums\tGame.Mode\tHub\t3",
            "V\tClient.Enums\tGame.Mode\tDraft\t10",
            "V\tClient.Enums\tGame.Mode\tAdventure\t13",
            "V\tClient.Enums\tGame.Flags\tA\t1",
            "V\tClient.Enums\tGame.Flags\tB\t2",
            "V\tClient.Enums\tGame.Flags\tC\t8",
            "V\tClient.Enums\tGame.State\tS0\t0",
            "V\tClient.Enums\tGame.State\tS1\t1",
            "V\tClient.Enums\tGame.State\tS2\t2",
            "V\tClient.Enums\tGame.State\tS3\t3",
            "V\tClient.Enums\tGame.Box\tZero\t0",
            "V\tClient.Enums\tGame.Box\tOne\t1",
            "V\tClient.Enums\tGame.Clear\tSolidColor\t2",
            "V\tClient.Enums\tGame.Wide\tMax32\t4294967295"
        }) Check(built.Rows.Contains(expected),"enum scan emits expected V row: "+expected);
        Check(!built.Rows.Contains("V\tClient.Enums\tGame.Clear\tColor\t2"),"alias directive pins SolidColor instead of Color");
        Check(!built.Rows.Contains("V\tClient.Enums\tGame.Wide\tAllBits\t18446744073709551615"),"conv.u8 zero-extends int32 -1 to 4294967295, not AllBits");
        Check(!built.Rows.Contains("V\tClient.Enums\tGame.State\tS4\t4"),"dense range switch emits only the covered range");
        // Finding #2: removing unused Color still passes SolidColor row; removing SolidColor fails it.
        string noColorDir=Path.Combine(dir,"no-color"), noSolidDir=Path.Combine(dir,"no-solid");
        Directory.CreateDirectory(noColorDir); Directory.CreateDirectory(noSolidDir);
        saveClient(Path.Combine(noColorDir,"Client.Enums.dll"),10,false,true);
        saveClient(Path.Combine(noSolidDir,"Client.Enums.dll"),10,true,false);
        Check(new BindingScan.Client(new[]{noColorDir}).Problem("V\tClient.Enums\tGame.Clear\tSolidColor\t2")==null,"removing unused alias Color does not break SolidColor row");
        Check(new BindingScan.Client(new[]{noSolidDir}).Problem("V\tClient.Enums\tGame.Clear\tSolidColor\t2")!=null,"removing pinned alias SolidColor fails V row");
        // Finding #3: drifted client fails BOTH manifest check AND Build regeneration (never silently drops 10).
        var driftedMeta=new BindingScan.Client(new[]{driftedDir});
        string driftedProblem=driftedMeta.Problem("V\tClient.Enums\tGame.Mode\tDraft\t10");
        Check(driftedProblem!=null && driftedProblem.Contains("Game.Mode.Draft=10") && driftedProblem.Contains("client has 11"),
            "drifted client fails V row with exact mismatch: "+driftedProblem);
        var driftedBuild=BindingScan.Build(new[]{pluginDll},driftedMeta,extraFile);
        Check(driftedBuild.Failures.Any(f=>f.Contains("unresolved enum value: Game.Mode=10")),
            "regeneration against shifted references fails instead of silently dropping Draft=10: "+string.Join("; ",driftedBuild.Failures));
        // Stale alias directive fails Build.
        File.WriteAllText(extraFile,"alias Game.Clear 2 SolidColor # used\nalias Game.Mode 99 Nope # stale\nskip-out-zero Plugin.TryBox # returns false\n");
        Check(BindingScan.Build(new[]{pluginDll},clientMeta,extraFile).Failures.Any(f=>f.Contains("stale alias") && f.Contains("Game.Mode 99")),
            "stale alias directive fails Build");
        File.WriteAllText(extraFile,"row V Game.Flags A 99 # wrong value\n");
        Check(BindingScan.Build(new[]{pluginDll},clientMeta,extraFile).Failures.Any(f=>f.Contains("Game.Flags.A=99") && f.Contains("client has 1")),
            "wrong V row in extra.txt fails against client DLLs");
        File.WriteAllText(extraFile,"row V Game.Flags A * # wildcard not allowed\n");
        Check(BindingScan.Build(new[]{pluginDll},clientMeta,extraFile).Failures.Any(f=>f.Contains("bad extra row")),
            "wildcard V row in extra.txt is rejected");

        // Finding #4 (wide range >= 32), #5 (unresolved flags mask), #6 (loop CFG back-edge + catch handler), #7 (duplicate enum across DLLs)
        var cfgAsm=new PersistedAssemblyBuilder(new AssemblyName("CfgPlugin"),typeof(object).Assembly);
        var cmod=cfgAsm.DefineDynamicModule("m");
        var ctype=cmod.DefineType("Cfg",TypeAttributes.Public);
        // Exclusive zero-based range (uint)state < 5 MUST record S0..S4 and NOT unresolved 5 (Finding #4)
        var exRange=ctype.DefineMethod("ExclusiveZeroRange",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gState}).GetILGenerator();
        var lex=exRange.DefineLabel();
        exRange.Emit(OpCodes.Ldarg_0); exRange.Emit(OpCodes.Ldc_I4_5); exRange.Emit(OpCodes.Blt_Un_S,lex);
        exRange.Emit(OpCodes.Ldc_I4_0); exRange.Emit(OpCodes.Ret);
        exRange.MarkLabel(lex); exRange.Emit(OpCodes.Ldc_I4_1); exRange.Emit(OpCodes.Ret);
        // conv.u native 64-bit widening: ldc.i4.m1; conv.u; conv.i8 -> 4294967295UL (Finding #7)
        var convU=ctype.DefineMethod("ConvUNative",MethodAttributes.Public|MethodAttributes.Static,typeof(void),Type.EmptyTypes).GetILGenerator();
        convU.Emit(OpCodes.Ldc_I4_M1); convU.Emit(OpCodes.Conv_U); convU.Emit(OpCodes.Conv_I8); convU.Emit(OpCodes.Call,takeWide); convU.Emit(OpCodes.Ret);
        // Mixed-validity checked conversion: {1, -1} merged then conv.ovf.u1 retains Game.Box.One=1
        var convOvf=ctype.DefineMethod("MixedConvOvf",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(bool)});
        var coil=convOvf.GetILGenerator();
        var coNeg=coil.DefineLabel(); var coJoin=coil.DefineLabel();
        coil.Emit(OpCodes.Ldarg_0); coil.Emit(OpCodes.Brtrue_S,coNeg);
        coil.Emit(OpCodes.Ldc_I4_1); coil.Emit(OpCodes.Br_S,coJoin);
        coil.MarkLabel(coNeg); coil.Emit(OpCodes.Ldc_I4_M1);
        coil.MarkLabel(coJoin); coil.Emit(OpCodes.Conv_Ovf_U1); coil.Emit(OpCodes.Box,gBox); coil.Emit(OpCodes.Call,takeObj); coil.Emit(OpCodes.Ret);
        // Back-edge loop propagating local into TakeMode (Finding #8)
        var loopM=ctype.DefineMethod("LoopMode",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(bool)});
        var lil=loopM.GetILGenerator();
        var lVal=lil.DeclareLocal(typeof(int)); var lHead=lil.DefineLabel(); var lEnd=lil.DefineLabel();
        lil.Emit(OpCodes.Ldc_I4_3); lil.Emit(OpCodes.Stloc,lVal);
        lil.MarkLabel(lHead); lil.Emit(OpCodes.Ldloc,lVal); lil.Emit(OpCodes.Call,takeMode);
        lil.Emit(OpCodes.Ldarg_0); lil.Emit(OpCodes.Brfalse_S,lEnd);
        lil.Emit(OpCodes.Ldc_I4,13); lil.Emit(OpCodes.Stloc,lVal); lil.Emit(OpCodes.Ldc_I4_0); lil.Emit(OpCodes.Starg_S,(byte)0);
        lil.Emit(OpCodes.Br_S,lHead);
        lil.MarkLabel(lEnd); lil.Emit(OpCodes.Ret);
        // Catch handler using enum constant (Finding #2)
        var catchM=ctype.DefineMethod("CatchMode",MethodAttributes.Public|MethodAttributes.Static,typeof(void),Type.EmptyTypes);
        var cil=catchM.GetILGenerator();
        cil.BeginExceptionBlock();
        cil.Emit(OpCodes.Nop);
        cil.BeginCatchBlock(typeof(Exception));
        cil.Emit(OpCodes.Pop); cil.Emit(OpCodes.Ldc_I4,10); cil.Emit(OpCodes.Call,takeMode);
        cil.EndExceptionBlock();
        cil.Emit(OpCodes.Ret);
        ctype.CreateType();
        string cfgDll=Path.Combine(dir,"cfg-plugin.dll"); cfgAsm.Save(cfgDll);
        var cfgBuild=BindingScan.Build(new[]{cfgDll},clientMeta,Path.Combine(dir,"no-extra"));
        Check(cfgBuild.Failures.Count==0,"exclusive range, conv.u, loop back-edge, and catch handler pass cleanly: "+string.Join("; ",cfgBuild.Failures));
        Check(cfgBuild.Rows.Contains("V\tClient.Enums\tGame.State\tS4\t4") && !cfgBuild.Failures.Any(f=>f.Contains("Game.State=5")),
            "exclusive zero-based < 5 emits S0..S4 without pinning excluded bound 5");
        Check(cfgBuild.Rows.Contains("V\tClient.Enums\tGame.Wide\tMax32\t4294967295") && !cfgBuild.Rows.Contains("V\tClient.Enums\tGame.Wide\tAllBits\t18446744073709551615"),
            "ldc.i4.m1; conv.u; conv.i8 widens to 4294967295");
        Check(cfgBuild.Rows.Contains("V\tClient.Enums\tGame.Box\tOne\t1"),
            "mixed-validity conv.ovf.u1 retains valid constant Game.Box.One=1");
        Check(cfgBuild.Rows.Contains("V\tClient.Enums\tGame.Mode\tHub\t3") && cfgBuild.Rows.Contains("V\tClient.Enums\tGame.Mode\tAdventure\t13"),
            "back-edge loop propagates both Hub and Adventure into TakeMode");
        Check(cfgBuild.Rows.Contains("V\tClient.Enums\tGame.Mode\tDraft\t10"),
            "catch handler enum constant Draft=10 is discovered");

        var edgeAsm=new PersistedAssemblyBuilder(new AssemblyName("EdgePlugin"),typeof(object).Assembly);
        var emod=edgeAsm.DefineDynamicModule("m");
        var etype=emod.DefineType("Edge",TypeAttributes.Public);
        var wideRange=etype.DefineMethod("WideRange",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),new[]{gState}).GetILGenerator();
        var lw=wideRange.DefineLabel();
        wideRange.Emit(OpCodes.Ldarg_0); wideRange.Emit(OpCodes.Ldc_I4,40); wideRange.Emit(OpCodes.Ble_Un_S,lw);
        wideRange.Emit(OpCodes.Ldc_I4_0); wideRange.Emit(OpCodes.Ret);
        wideRange.MarkLabel(lw); wideRange.Emit(OpCodes.Ldc_I4_1); wideRange.Emit(OpCodes.Ret);
        var badMask=etype.DefineMethod("BadMask",MethodAttributes.Public|MethodAttributes.Static,typeof(void),Type.EmptyTypes).GetILGenerator();
        badMask.Emit(OpCodes.Ldc_I4,16); badMask.Emit(OpCodes.Call,takeFlags); badMask.Emit(OpCodes.Ret);
        // > 64 distinct constants merged into an int local must propagate Overflow through ldloc to TakeMode.
        var ovfM=etype.DefineMethod("OverflowLocal",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{typeof(int)});
        var ovfil=ovfM.GetILGenerator();
        var oLocal=ovfil.DeclareLocal(typeof(int));
        var oJoin=ovfil.DefineLabel();
        for(int i=0;i<65;i++) {
            var oNext=ovfil.DefineLabel();
            ovfil.Emit(OpCodes.Ldarg_0); ovfil.Emit(OpCodes.Ldc_I4,i); ovfil.Emit(OpCodes.Bne_Un,oNext);
            ovfil.Emit(OpCodes.Ldc_I4,i); ovfil.Emit(OpCodes.Stloc,oLocal); ovfil.Emit(OpCodes.Br,oJoin);
            ovfil.MarkLabel(oNext);
        }
        ovfil.Emit(OpCodes.Ldc_I4_0); ovfil.Emit(OpCodes.Stloc,oLocal);
        ovfil.MarkLabel(oJoin); ovfil.Emit(OpCodes.Ldloc,oLocal); ovfil.Emit(OpCodes.Call,takeMode); ovfil.Emit(OpCodes.Ret);
        etype.CreateType();
        string edgeDll=Path.Combine(dir,"edge-plugin.dll"); edgeAsm.Save(edgeDll);
        var edgeBuild=BindingScan.Build(new[]{edgeDll},clientMeta,Path.Combine(dir,"no-extra"));
        Check(edgeBuild.Failures.Any(f=>f.Contains("enum range too wide") && f.Contains("Game.State")),
            "wide enum range > 32 reports a failure instead of dropping silently");
        Check(edgeBuild.Failures.Any(f=>f.Contains("unresolved flags mask") && f.Contains("Game.Flags=16")),
            "unresolved [Flags] mask reports a failure instead of dropping silently");
        Check(edgeBuild.Failures.Any(f=>f.Contains("enum constant set overflow") && f.Contains("Game.Mode")),
            "overflowing constant set propagated through local fails Build: "+string.Join("; ",edgeBuild.Failures));
        // Duplicate enum name across two client DLLs resolves to the referenced assembly.
        string dllA=Path.Combine(dupDir,"Client.A.dll"), dllB=Path.Combine(dupDir,"Client.B.dll");
        Action<string,string,int> saveDup=(path,asmName,val)=>{
            var lib=new PersistedAssemblyBuilder(new AssemblyName(asmName),typeof(object).Assembly);
            var m=lib.DefineDynamicModule("m");
            var en=m.DefineEnum("Shared.Kind",TypeAttributes.Public,typeof(int)); en.DefineLiteral("X",val); var et=en.CreateType();
            var h=m.DefineType("Shared.Use"+asmName.Last(),TypeAttributes.Public);
            h.DefineMethod("Take",MethodAttributes.Public|MethodAttributes.Static,typeof(void),new[]{et}).GetILGenerator().Emit(OpCodes.Ret);
            h.CreateType(); lib.Save(path);
        };
        saveDup(dllA,"Client.A",1); saveDup(dllB,"Client.B",7);
        var takeB=AssemblyLoadContextFor(dllB).GetType("Shared.UseB").GetMethod("Take");
        var dupPlug=new PersistedAssemblyBuilder(new AssemblyName("DupPlugin"),typeof(object).Assembly);
        var dm=dupPlug.DefineDynamicModule("m");
        var dt=dm.DefineType("Dup",TypeAttributes.Public);
        var dmRun=dt.DefineMethod("Run",MethodAttributes.Public|MethodAttributes.Static,typeof(void),Type.EmptyTypes).GetILGenerator();
        dmRun.Emit(OpCodes.Ldc_I4_7); dmRun.Emit(OpCodes.Call,takeB); dmRun.Emit(OpCodes.Ret);
        dt.CreateType();
        string dupPlugDll=Path.Combine(dir,"dup-plugin.dll"); dupPlug.Save(dupPlugDll);
        var dupMeta=new BindingScan.Client(new[]{dupDir});
        var dupBuild=BindingScan.Build(new[]{dupPlugDll},dupMeta,Path.Combine(dir,"no-extra"));
        Check(dupBuild.Failures.Count==0 && dupBuild.Rows.Contains("V\tClient.B\tShared.Kind\tX\t7"),
            "duplicate enum name across DLLs resolves to referenced Client.B: "+string.Join("; ",dupBuild.Failures)+" rows="+string.Join(",",dupBuild.Rows.Where(r=>r.StartsWith("V\t"))));
    }
    const int ClientChecks42=42;
    static void PatchBodyTests(string temp) {
        string bodyPlugin=CraftBinder(Path.Combine(temp,"binder-body"),false,out string bodyClient,true);
        var bodyReferences=new BindingScan.Client(new[]{Path.GetDirectoryName(bodyClient)});
        var bodyScan=BindingScan.Build(new[]{bodyPlugin},bodyReferences,Path.Combine(temp,"no-extra"));
        Check(bodyReferences.NoBody("Game.Base","Overloaded","()") && !bodyReferences.NoBody("Game.Base","Overloaded","(System.Int32)") && !bodyReferences.NoBody("Game.Base","Overloaded","*") && !bodyReferences.NoBody("Game.Base","Overloaded","(System.String)"),"body checks respect overloads and unresolved targets");
        Check(bodyScan.Failures.Count==1 && bodyScan.Failures[0].Contains("Binder.Run") && bodyScan.Failures[0].Contains("Game.Base.Target") && bodyScan.Failures[0].Contains("concrete override"),"abstract patch fails and concrete override passes: "+string.Join("; ",bodyScan.Failures));
    }
    static BindingScan.Client StrippedClient(string dir,string client,params string[] keep) {
        string folder=Path.Combine(dir,"stripped"); Directory.CreateDirectory(folder);
        StripClient(Path.Combine(folder,"Client.Game.dll"),keep);
        return new BindingScan.Client(new[]{folder});
    }
}
