// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Offline checks for the stable GameTest PerformanceProbe. Stubs stand in for Unity, the mod API and the product types.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
namespace UnityEngine {
 public class Object {
  static int next; readonly int instanceId=++next; public string name; internal bool destroyed;
  public int GetInstanceID()=>instanceId;
  public static void DontDestroyOnLoad(object o) {}
  public static Object[] FindObjectsByType(Type t,FindObjectsInactive inactive,FindObjectsSortMode mode)=>GameObject.All.Where(c=>t.IsInstanceOfType(c) && !c.destroyed && !c.gameObject.destroyed && (inactive==FindObjectsInactive.Include || c.gameObject.activeInHierarchy)).Cast<Object>().ToArray();
  public static T[] FindObjectsByType<T>(FindObjectsSortMode mode) where T:Object=>GameObject.All.OfType<T>().Where(c=>!c.destroyed && !((Component)(Object)c).gameObject.destroyed && ((Component)(Object)c).gameObject.activeInHierarchy).ToArray(); public static void Destroy(object o) { if(o is Object x) x.destroyed=true; }
  static bool Dead(Object o)=>ReferenceEquals(o,null) || o.destroyed;
  public static bool operator==(Object a,Object b) { if(Dead(a) || Dead(b)) return Dead(a) && Dead(b); return ReferenceEquals(a,b); }
  public static bool operator!=(Object a,Object b)=>!(a==b);
  public override bool Equals(object o)=>o is Object x && this==x; public override int GetHashCode()=>instanceId;
 }
 public class Component : Object { public GameObject gameObject { get; internal set; } public Transform transform=>gameObject.transform; public T[] GetComponents<T>()=>gameObject.GetComponents<T>(); }
 public class Behaviour : Component { public bool enabled { get; set; } = true; public bool isActiveAndEnabled=>enabled && gameObject.activeInHierarchy; }
 public class MonoBehaviour : Behaviour {}
 public class GameObject : Object {
  readonly List<Component> components=new List<Component>();
  internal static readonly List<Component> All=new List<Component>(); internal static readonly List<GameObject> Objects=new List<GameObject>();
  public SceneManagement.Scene scene { get; set; }
  public GameObject(string s,params Type[] types) { name=s; transform=types.Contains(typeof(RectTransform))?new RectTransform(this):new Transform(this); components.Add(transform); }
  public T AddComponent<T>() where T:Component,new() { var c=new T(); c.gameObject=this; components.Add(c); All.Add(c); return c; }
  public T[] GetComponents<T>()=>components.OfType<T>().ToArray();
  public T GetComponent<T>()=>components.OfType<T>().FirstOrDefault();
  public T[] GetComponentsInChildren<T>(bool includeInactive) { var r=new List<T>(); void Walk(Transform t) { r.AddRange(t.gameObject.GetComponents<T>()); for(int i=0;i<t.childCount;i++) Walk(t.GetChild(i)); } Walk(transform); return r.ToArray(); }
  public Transform transform { get; }
  public bool activeSelf { get; private set; } = true;
  public void SetActive(bool v) { activeSelf=v; }
  public bool activeInHierarchy=>activeSelf && (transform.parent==null || transform.parent.gameObject.activeInHierarchy);
 }
 public class Transform : Component {
  readonly List<Transform> children=new List<Transform>();
  internal Transform(GameObject g) { gameObject=g; }
  public Transform parent { get; private set; }
  public Vector3 position { get; set; }
  public Quaternion rotation { get; set; } = new Quaternion(0,0,0,1);
  public Vector3 eulerAngles { get; set; }
  public new string name { get=>gameObject.name; set=>gameObject.name=value; }
  public int childCount=>children.Count; public Transform GetChild(int i)=>children[i];
  public void SetParent(Transform p) { parent?.children.Remove(this); parent=p; p?.children.Add(this); }
 }
 public enum FindObjectsSortMode { None, InstanceID }
 public enum FindObjectsInactive { Exclude, Include }
 public static class Resources { public static Object[] FindObjectsOfTypeAll(Type t)=>GameObject.All.Where(c=>t.IsInstanceOfType(c) && !c.destroyed).Cast<Object>().Concat(GameObject.Objects.Where(g=>t.IsInstanceOfType(g) && !g.destroyed)).ToArray(); }
 public class RectTransform : Transform {
  internal RectTransform(GameObject g):base(g) {}
  public Vector3[] corners=new Vector3[4]; public Rect rect { get; set; }
  public void GetWorldCorners(Vector3[] a) { Array.Copy(corners,a,4); }
  public Vector2 sizeDelta { get=>default(Vector2); set=>throw new InvalidOperationException("probe wrote sizeDelta"); }
 }
 public struct Vector2 { public float x,y; public Vector2(float x,float y) { this.x=x; this.y=y; } }
 public struct Rect { public float width,height; public Rect(float w,float h) { width=w; height=h; } }
 public struct Color { public float r,g,b,a; public Color(float r,float g,float b,float a) { this.r=r; this.g=g; this.b=b; this.a=a; } }
 public enum RenderMode { ScreenSpaceOverlay, ScreenSpaceCamera, WorldSpace }
 public enum TextAnchor { UpperLeft, UpperCenter, UpperRight, MiddleLeft, MiddleCenter, MiddleRight, LowerLeft, LowerCenter, LowerRight }
 public enum FontStyle { Normal, Bold, Italic, BoldAndItalic }
 public static class Screen { public static int width=2560, height=1440; public static float dpi=96; }
 public class Camera : Behaviour { public Vector2 offset; }
 public class Canvas : Behaviour {
  public RenderMode renderMode; public float scaleFactor=1, referencePixelsPerUnit=100; public int sortingOrder; public Camera worldCamera;
  public bool isRootCanvas { get { for(var x=transform.parent;x!=null;x=x.parent) if(x.GetComponents<Canvas>().Length!=0) return false; return true; } }
 }
 public class CanvasRenderer : Component { public float inheritedAlpha=1; public float GetInheritedAlpha()=>inheritedAlpha; }
 public class Sprite : Object {} public class Font : Object {}
 public static class RectTransformUtility { public static Vector2 WorldToScreenPoint(Camera cam,Vector3 p)=>cam==null?new Vector2(p.x,p.y):new Vector2(p.x+cam.offset.x,p.y+cam.offset.y); }
 public struct Quaternion { public float x,y,z,w; public Quaternion(float x,float y,float z,float w) { this.x=x; this.y=y; this.z=z; this.w=w; } }
 public struct Vector3 {
  public float x,y,z; public Vector3(float x,float y,float z) { this.x=x; this.y=y; this.z=z; }
  public static Vector3 operator+(Vector3 a,Vector3 b)=>new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
  public static Vector3 operator-(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
  public float magnitude=>(float)Math.Sqrt(x*x+y*y+z*z);
 }
 public struct Bounds { public Vector3 center, extents; public Bounds(Vector3 c,Vector3 e) { center=c; extents=e; } }
 public struct BoundingSphere { public Vector3 position; public float radius; public BoundingSphere(Vector3 p,float r) { position=p; radius=r; } }
 public class Mesh : Object {
  public Vector3[] data=new Vector3[0]; public bool readable=true; public static int VertexReads;
  public Vector3[] vertices { get { VertexReads++; return (Vector3[])data.Clone(); } set=>throw new InvalidOperationException("probe wrote mesh vertices"); }
  public int vertexCount=>data.Length; public bool isReadable=>readable; public Bounds bounds { get; set; }
 }
 public class MeshFilter : Component {
  public static int InstanceReads; Mesh shared;
  public Mesh sharedMesh { get=>shared; set=>shared=value; }
  public Mesh mesh { get { InstanceReads++; return shared; } set=>shared=value; }
 }
 public class Renderer : Component {
  public static int EnabledWrites; bool on=true;
  public bool enabled { get=>on; set { EnabledWrites++; on=value; } }
  public Bounds bounds { get; set; }
 }
 public class MeshRenderer : Renderer {}
 public static class Time { public static int frameCount; } public static class Debug { public static readonly List<string> Lines=new List<string>(); public static void Log(object x) { Lines.Add("INF "+x); } public static void LogError(object x) { Lines.Add("ERR "+x); Console.WriteLine("  [LogError] "+x); } } }
namespace UnityEngine.UI {
 using UnityEngine;
 public class Graphic : MonoBehaviour {
  public static int Writes, CanvasRendererReads; Color c=new Color(1,1,1,1);
  public Color color { get=>c; set { Writes++; c=value; } } internal void Tint(Color x) { c=x; }
  public bool raycastTarget { get; set; } = true;
  public CanvasRenderer canvasRenderer { get { CanvasRendererReads++; return gameObject.GetComponent<CanvasRenderer>(); } }
 }
 public class MaskableGraphic : Graphic {}
 public class Image : MaskableGraphic {
  public enum Type { Simple, Sliced, Tiled, Filled }
  Sprite s; internal bool broken; public Type type { get; set; }
  public Sprite sprite { get { if(broken) throw new InvalidOperationException("sprite unreadable"); return s; } set { Writes++; s=value; } } internal void Use(Sprite x) { s=x; }
 }
 public class Text : MaskableGraphic { public string text; public Font font; public int fontSize; public bool resizeTextForBestFit, supportRichText=true; public FontStyle fontStyle; public TextAnchor alignment; }
 public class RectOffset { public int left,right,top,bottom; public RectOffset(int l,int r,int t,int b) { left=l; right=r; top=t; bottom=b; } }
 public abstract class LayoutGroup : MonoBehaviour { public RectOffset padding { get; set; } = new RectOffset(0,0,0,0); public TextAnchor childAlignment { get; set; } }
 public abstract class HorizontalOrVerticalLayoutGroup : LayoutGroup { public float spacing { get; set; } public bool childControlWidth { get; set; } = true; public bool childControlHeight { get; set; } = true; public bool childForceExpandWidth { get; set; } public bool childForceExpandHeight { get; set; } }
 public class HorizontalLayoutGroup : HorizontalOrVerticalLayoutGroup {} public class VerticalLayoutGroup : HorizontalOrVerticalLayoutGroup {}
 public class GridLayoutGroup : LayoutGroup { public enum Constraint { Flexible, FixedColumnCount, FixedRowCount } public Vector2 spacing { get; set; } public Vector2 cellSize { get; set; } public Constraint constraint { get; set; } }
 public class LayoutElement : MonoBehaviour { public bool ignoreLayout { get; set; } public float minWidth { get; set; } = -1; public float minHeight { get; set; } = -1; public float preferredWidth { get; set; } = -1; public float preferredHeight { get; set; } = -1; public float flexibleWidth { get; set; } = -1; public float flexibleHeight { get; set; } = -1; }
 public struct ColorBlock { public Color normalColor, highlightedColor, pressedColor, selectedColor, disabledColor; public float colorMultiplier; }
 public class Selectable : MonoBehaviour {
  public enum Transition { None, ColorTint, SpriteSwap, Animation }
  protected enum SelectionState { Normal, Highlighted, Pressed, Selected, Disabled }
  public static int Writes; bool on=true; internal bool groupsAllow=true; internal int state;
  public bool interactable { get=>on; set { Writes++; on=value; } } internal void Allow(bool v) { on=v; }
  public bool IsInteractable()=>on && groupsAllow;
  public Transition transition { get; set; } public ColorBlock colors { get; set; } public Graphic targetGraphic { get; set; }
  protected SelectionState currentSelectionState=>(SelectionState)state;
 }
 public class Button : Selectable {}
 public class Toggle : Selectable { bool v; public bool isOn { get=>v; set { Writes++; v=value; } } internal void Set(bool x) { v=x; } }
}
namespace TMPro {
 public class TMP_FontAsset : UnityEngine.Object {}
 [Flags] public enum FontStyles { Normal=0, Bold=1, Italic=2, UpperCase=16, SmallCaps=32 }
 public enum TextAlignmentOptions { TopLeft=257, Top=258, Left=513, Center=514, Right=516, MidlineLeft=4097 }
 public class TMP_Text : UnityEngine.UI.MaskableGraphic { public string text; public TMP_FontAsset font; public float fontSize; public bool enableAutoSizing, richText=true; public FontStyles fontStyle; public TextAlignmentOptions alignment; }
 public class TextMeshProUGUI : TMP_Text {}
}
namespace Helpers.Culling {
 using UnityEngine;
 public class CullingManager {
  public class Token { public int Index { get; internal set; } public bool IsRemoved { get; internal set; } public CullingManager Manager; }
  internal string _managerName="Scenery"; internal BoundingSphere[] _spheres=new BoundingSphere[8]; internal readonly HashSet<Token> _needsUpdate=new HashSet<Token>();
  public Token Add(Vector3 p,float r,int index) { var t=new Token{Index=index,Manager=this}; _spheres[index]=new BoundingSphere(p,r); return t; }
 }
}
namespace BezierCurveMesh {
 public abstract class CurveMeshBuilderBase : UnityEngine.MonoBehaviour {
  protected UnityEngine.Transform meshContainer; UnityEngine.Renderer[] _renderers; Helpers.Culling.CullingManager.Token _cullingToken; UnityEngine.Vector3 _boundsCenterLocal; float _boundsRadius;
  public void Setup(UnityEngine.Transform container,UnityEngine.Renderer[] renderers,Helpers.Culling.CullingManager.Token token,UnityEngine.Vector3 center,float radius) { meshContainer=container; _renderers=renderers; _cullingToken=token; _boundsCenterLocal=center; _boundsRadius=radius; }
 }
}
namespace Track { public class TrackCurveMeshBuilder : BezierCurveMesh.CurveMeshBuilderBase {} }
namespace Track.Crossings { public class GradeCrossingController : UnityEngine.MonoBehaviour { public bool SignalBell { get; set; } public string KeyBell; } }
namespace UnityEngine { public class AudioClip : Object {} public class AudioSource : Behaviour { public bool isPlaying; public float time; public float volume=1; public AudioClip clip; } }
namespace UnityEngine.SceneManagement {
 public struct Scene { public string name; public bool isLoaded; public UnityEngine.GameObject[] roots; public UnityEngine.GameObject[] GetRootGameObjects()=>roots; public bool IsValid()=>name!=null; }
 public static class SceneManager { public static readonly List<Scene> Loaded=new List<Scene>(); public static int sceneCount=>Loaded.Count; public static Scene GetSceneAt(int i)=>Loaded[i]; }
}
namespace Railroader.Modding { public interface IModContext { string ModDirectory {get;} } public interface IModEntryPoint { void OnModLoad(IModContext c); void OnModUnload(); } public interface IWorldLifecycle { void OnWorldLoad(); void OnWorldUnload(); } }
namespace RailroaderScenePatcher.Session {
 public class NativeInventory { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public IEnumerable<int> Discover()=>new[]{1,2}; }
 public class PatcherBehaviour { string PresentationSnapshot()=>""; string TerrainSnapshot()=>""; }
 public static class SceneHierarchy { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] internal static IReadOnlyList<object> LoadedAt(string scene,string path)=>new object[0]; }
}
namespace RailroaderScenePatcher.Families {
 public class TrackMarkerWorld { public string PatternProblem(object x)=>null; public object Resolve(object x)=>null; }
 // LocationSignFamily supplies an optional target. This stub omits InspectedTarget.Validate and PatcherBehaviour.Inspect.
 public class LocationSignFamily { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public bool MatchesTarget(object go)=>false; }
}
namespace RailroaderScenePatcher.UI.Window {
 public class NativePresentation { void RequestRefresh() {} }
}
namespace RailroaderScenePatcher.World {
 // The probe times Scan through MoveNext. PatcherBehaviour.Step, SceneInventory.PinCompared/ReobserveRelated,
 // NativeInventory.Observe and TrackMarkerWorld.Referrers are deliberately absent from this stub build.
 public class SpatialSelectionScene { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public IEnumerable<object> Find(object identity)=>new List<object>{identity}; internal IEnumerable<int> Scan(int kind,bool inspectOnly=false) { for(int i=0;i<3;i++) yield return i+kind; } }
}
namespace RailroaderScenePatcher.Core.Scene {
 public class SceneInventory { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public void CheckFreshness() {} [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public void AdvanceFreshnessCheck(Func<bool> budget) {} [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public void CancelFreshnessCheck() {} public void Refresh() {} }
}
namespace RailroaderScenePatcher.Core.Editing {
 public class PatchEditingSession { bool MetadataOutstanding=>false; public object Outstanding(bool b)=>null; [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public object ReconcileTrackFollowing()=>null; }
 public class PlacementGesture { public void Preview(object p) {} public void Complete() {} }
}
#pragma warning disable CS0067 // stand-in events are filled through their backing fields
namespace Map.Runtime { public class MapManager : UnityEngine.MonoBehaviour { static MapManager _instance; public static MapManager Instance=>_instance; internal static void Use(MapManager m) { _instance=m; } public event Action<int> OnTileBuilt; } }
namespace Game.Diagnostics { public class MessageCollector { public static MessageCollector Shared { get; set; } public event Action<string> OnMessageAdded; public event Action<string> OnMessageUpdated; } }
namespace Core { public class UndoManager { public event Action DidChange; } }
namespace Game.MapEditor { public class MapEditor { readonly Core.UndoManager _undoManager=new Core.UndoManager(); public Core.UndoManager UndoManager=>_undoManager; } public class MapEditorController : UnityEngine.MonoBehaviour { public static MapEditorController Shared { get; set; } readonly MapEditor _mapEditor=new MapEditor(); public MapEditor MapEditor=>_mapEditor; } }
namespace UI.Windows { public class Window : UnityEngine.MonoBehaviour { public event Action<bool> OnShownDidChange; public event Action<UnityEngine.Vector2> OnDidResize; } }
namespace Game.Events { public class WorldDidMoveEvent {} }
namespace RailroaderScenePatcher.World { public class GizmoController : UnityEngine.MonoBehaviour {} }
namespace RailroaderScenePatcher.UI.Window { public sealed class ScenePatchWindow : UnityEngine.MonoBehaviour { internal global::UI.Windows.Window NativeWindow=>gameObject.GetComponent<global::UI.Windows.Window>(); } }
#pragma warning restore CS0067
public class CustomEventSource { Action backing; public event Action Changed { add { backing+=value; } remove { backing-=value; } } }
// Shaped like EventBetter 0.6.2: Dictionary<Type, EventEntry> s_entries with parallel listener, handler and flag lists.
public static class EventBetter {
 class EventEntry { public readonly List<object> listeners=new List<object>(); public readonly List<Delegate> handlers=new List<Delegate>(); public readonly List<int> flags=new List<int>(); }
 static Dictionary<Type,EventEntry> s_entries=new Dictionary<Type,EventEntry>();
 internal static object Store=>s_entries;
 internal static void Add(Type t,object listener,Delegate handler) { if(!s_entries.TryGetValue(t,out var e)) s_entries[t]=e=new EventEntry(); e.listeners.Add(listener); e.handlers.Add(handler); e.flags.Add(1); }
 internal static void Clear() { s_entries.Clear(); }
}
class Test {
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
 static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
 static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,F).Invoke(o,a);
 static void Assert(bool b,string m) { if(!b) throw new Exception("FAIL "+m); Console.WriteLine("PASS "+m); }
 static void Assert(bool b,string m,string detail) { if(!b) throw new Exception("FAIL "+m+" ["+detail+"]"); Console.WriteLine("PASS "+m+"  ["+detail+"]"); }
 static string Request(string output,string mode) { string id=Guid.NewGuid().ToString("N"); File.WriteAllText(Path.Combine(output,"Performance-"+id+".request.json"),new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=DateTime.UtcNow.ToString("o",System.Globalization.CultureInfo.InvariantCulture),["phase"]="test",["mode"]=mode,["durationSeconds"]=1}.ToString()); return id; }
 static JObject Result(string output,string id)=>JObject.Parse(File.ReadAllText(Path.Combine(output,"Performance-"+id+".result.json")));
 static int Main(string[] args) {
  if(args.Length>0 && args[0]=="--product") {
   if(args.Length==3) return ProductTargets(args[1],args[2]);
   Console.Error.WriteLine("Usage: Tests.exe --product <build directory> <game managed directory>");
   return 1;
  }
  if(args.Length==3 && args[0]=="--serve-handlers") return ServeHandlers(args[1],double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture));
  string root=args[0], output=Path.Combine(root,"output"), mod=Path.Combine(root,"mod"); Directory.CreateDirectory(output); Directory.CreateDirectory(mod);
  PerformanceObserver.IdentityAssemblies=new string[0];
  PerformanceObserver.ProductAssemblies=new string[0];
  string config=Path.Combine(mod,"PerformanceProbe.config.json"); string commit=new string('a',40);
  File.WriteAllText(config,new JObject{["outputDirectory"]=output,["sourceCommit"]=commit,["helperDirectory"]=output}.ToString());
  bool threw=false; try { new PerformanceObserver().Init(mod); } catch(InvalidDataException) { threw=true; } Assert(threw,"old helper config field refused");
  File.WriteAllText(config,new JObject{["outputDirectory"]=output,["sourceCommit"]="abc"}.ToString());
  threw=false; try { new PerformanceObserver().Init(mod); } catch(InvalidDataException) { threw=true; } Assert(threw,"short commit refused");
  File.WriteAllText(config,new JObject{["outputDirectory"]=output,["sourceCommit"]=commit}.ToString());

  // Frames window without a helper; identity is observed at runtime.
  var p=new PerformanceObserver(); p.Init(mod); p.Loaded(); Assert(p.State=="idle" && p.DisabledReason==null,"preflight resolves all targets and Harmony");
  System.Threading.Thread.Sleep(30);
  string id=Request(output,"frames"); Call(p,"CheckRequest"); Assert(p.State=="recording","frames request starts recording immediately");
  for(int i=0;i<3;i++) { UnityEngine.Time.frameCount++; Call(p,"Update"); System.Threading.Thread.Sleep(2); }
  Set(p,"deadline",0L); UnityEngine.Time.frameCount++; Call(p,"Update");
  var r=Result(output,id); Assert((string)r["status"]=="complete","frames window completes");
  var keys=new[]{"schemaVersion","status","request","utc","processId","observerEpoch","observerLoadId","frequency","startTicks","startUtc","frames","calls","methods","omittedCallRecords","droppedFrames","droppedCalls","captureErrors","initialChallenge","finalChallenge","errors"};
  Assert(r.Properties().Select(x=>x.Name).SequenceEqual(keys),"result keeps the Issue45 field set and order");
  Assert((string)r["initialChallenge"]["kind"]=="probe-runtime-identity" && (string)r["finalChallenge"]["sourceCommit"]==commit && (string)r["initialChallenge"]["loadId"]==(string)r["finalChallenge"]["loadId"],"identity objects carry commit and load");
  var bindings=(JArray)r["initialChallenge"]["runtimeBindings"]; string self=typeof(Test).Assembly.Location;
  Assert(bindings.Count==1 && (string)bindings[0]["path"]==self && ((string)bindings[0]["sha256"]).Length==64,"runtime hash of loaded assembly recorded");
  Assert(((JArray)r["frames"]).Count>=3,"frames sampled");

  // Timed window patches, records and unpatches.
  System.Threading.Thread.Sleep(30);
  id=Request(output,"timed"); Call(p,"CheckRequest"); Assert(p.State=="recording","timed request starts");
  new RailroaderScenePatcher.Core.Scene.SceneInventory().AdvanceFreshnessCheck(()=>true); new RailroaderScenePatcher.Session.NativeInventory().Discover();
  Set(p,"deadline",0L); Call(p,"Update"); r=Result(output,id);
  Assert((string)r["status"]=="complete" && r["calls"].Any(x=>((string)x["method"]).EndsWith(".AdvanceFreshnessCheck")),"timed window captures AdvanceFreshnessCheck");
  var missingOptional=((JArray)r["initialChallenge"]["missingOptionalTargets"]).Select(x=>(string)x).ToArray();
  Assert(string.Join(",",missingOptional)=="RailroaderScenePatcher.Core.Scene.InspectedTarget.Validate/3,RailroaderScenePatcher.Session.PatcherBehaviour.Inspect/1,RailroaderScenePatcher.Session.PatcherBehaviour.Step/1,RailroaderScenePatcher.Core.Scene.SceneInventory.PinCompared/1,RailroaderScenePatcher.Session.NativeInventory.Observe/2,RailroaderScenePatcher.Core.Scene.SceneInventory.ReobserveRelated/1,RailroaderScenePatcher.Families.TrackMarkerWorld.Referrers/2,RailroaderScenePatcher.Session.PatcherBehaviour.OnGUI/0,RailroaderScenePatcher.World.SpatialSelection.Draw/8,RailroaderScenePatcher.World.WorldSelectionOverlay.Draw/16,RailroaderScenePatcher.World.WorldSelectionOverlay.ProjectAll/7,RailroaderScenePatcher.World.WorldSelectionOverlay.Measure/7,RailroaderScenePatcher.World.WorldSelectionOverlay.Groups/6,RailroaderScenePatcher.World.WorldSelectionOverlay.OwnFrames/6,RailroaderScenePatcher.World.WorldSelectionOverlay.Resolve/6,RailroaderScenePatcher.World.WorldSelectionOverlay.DrawOutlines/2,RailroaderScenePatcher.World.WorldSelectionOverlay.DrawTracks/4,RailroaderScenePatcher.World.WorldSelectionOverlay.Observe/8,RailroaderScenePatcher.World.WorldSelectionOverlay.Lods/1,RailroaderScenePatcher.Railroader.RendererBoxes.Own/3,RailroaderScenePatcher.Core.Scene.ObjectMarkingGeometry.PieceOf/4,RailroaderScenePatcher.Core.Scene.ObjectMarkingGeometry.GroupFrame/8,RailroaderScenePatcher.Core.Scene.WorldPick.Resolve/4" && p.DisabledReason==null,"optional targets missing in this build are listed and do not disable the probe",string.Join(",",missingOptional));
  // A window with more calls than the probe keeps one by one still counts every call in its method's totals.
  System.Threading.Thread.Sleep(30);
  int limit=(int)typeof(PerformanceObserver).GetField("CallLimit",BindingFlags.NonPublic|BindingFlags.Static).GetRawConstantValue();
  id=Request(output,"timed"); Call(p,"CheckRequest");
  var many=new RailroaderScenePatcher.Core.Scene.SceneInventory(); for(int i=0;i<limit+25;i++) many.AdvanceFreshnessCheck(()=>true);
  Set(p,"deadline",0L); Call(p,"Update"); var big=Result(output,id);
  var advance=big["methods"].Single(x=>((string)x["method"]).EndsWith(".AdvanceFreshnessCheck"));
  Assert((string)big["status"]=="complete" && (long)advance["calls"]==limit+25 && (long)advance["totalTicks"]>=(long)advance["maxTicks"] && ((JArray)big["calls"]).Count==limit && (int)big["omittedCallRecords"]==25 && (int)big["droppedCalls"]==0,
   "calls past the record limit are counted in the method totals and the window stays complete","calls="+(long)advance["calls"]+" records="+((JArray)big["calls"]).Count+" omitted="+(int)big["omittedCallRecords"]);
  System.Threading.Thread.Sleep(30);
  id=Request(output,"timed"); Call(p,"CheckRequest");
  var board=new RailroaderScenePatcher.Families.LocationSignFamily(); board.MatchesTarget("a"); board.MatchesTarget("b"); board.MatchesTarget("c"); new RailroaderScenePatcher.Core.Editing.PatchEditingSession().ReconcileTrackFollowing(); RailroaderScenePatcher.Session.SceneHierarchy.LoadedAt("s","a"); RailroaderScenePatcher.Session.SceneHierarchy.LoadedAt("s","b"); var spatial=new RailroaderScenePatcher.World.SpatialSelectionScene(); spatial.Find("id"); int scanned=spatial.Scan(10).Sum();
  Set(p,"deadline",0L); Call(p,"Update"); r=Result(output,id);
  int finds=r["calls"].Count(x=>(string)x["method"]=="RailroaderScenePatcher.Families.LocationSignFamily.MatchesTarget"), reconciles=r["calls"].Count(x=>(string)x["method"]=="RailroaderScenePatcher.Core.Editing.PatchEditingSession.ReconcileTrackFollowing");
  int loadedAt=r["calls"].Count(x=>(string)x["method"]=="RailroaderScenePatcher.Session.SceneHierarchy.LoadedAt"), spatialFind=r["calls"].Count(x=>(string)x["method"]=="RailroaderScenePatcher.World.SpatialSelectionScene.Find");
  var scanCalls=r["calls"].Where(x=>((string)x["method"]).StartsWith("RailroaderScenePatcher.World.SpatialSelectionScene+<Scan>") && ((string)x["method"]).EndsWith(".MoveNext")).ToArray();
  Assert(loadedAt==2 && spatialFind==1 && scanned==33 && scanCalls.Length==4 && scanCalls.Count(x=>(bool?)x["moveNextResult"]==true)==3 && scanCalls.Count(x=>(bool?)x["moveNextResult"]==false)==1,"#70 b targets: static LoadedAt x2, Find x1, and the Scan iterator timed per MoveNext (3 elements + end)","loadedAt="+loadedAt+" find="+spatialFind+" scan="+scanCalls.Length+" sum="+scanned);
  Assert((string)r["status"]=="complete" && finds==3 && reconciles==1 && r["calls"].All(x=>(long)x["durationTicks"]>=0),"present optional targets are timed and counted (LocationSignFamily.MatchesTarget x3, ReconcileTrackFollowing x1)","finds="+finds+" reconciles="+reconciles);
  int before=((JArray)r["calls"]).Count; var calls=(System.Collections.ICollection)Get(p,"calls"); new RailroaderScenePatcher.Core.Scene.SceneInventory().AdvanceFreshnessCheck(()=>true); Assert(calls.Count==before,"patches removed after window");

  WatchTests(p,output,commit);
  AudioTests(p,output);
  GeometryTests(p,output,commit);
  UiStyleTests(p,output,commit);

  // World unload during a window gives an incomplete result.
  System.Threading.Thread.Sleep(30); id=Request(output,"frames"); Call(p,"CheckRequest"); p.Unloaded(); Assert((string)Result(output,id)["status"]=="incomplete","world unload makes window incomplete");

  // Missing Harmony target: loud disable, requests rejected.
  var saved=PerformanceObserver.Targets; PerformanceObserver.Targets=saved.Concat(new[]{new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","RemovedInThisBuild","0",""}}).ToArray();
  UnityEngine.Debug.Lines.Clear(); var d=new PerformanceObserver(); d.Init(mod); d.Loaded();
  Assert(d.State=="disabled" && d.DisabledReason.Contains("RemovedInThisBuild"),"missing Harmony target disables the probe");
  Assert(UnityEngine.Debug.Lines.Any(l=>l.StartsWith("ERR [GameTest PerformanceProbe] DISABLED: Harmony target missing")),"disable is logged as an error");
  id=Request(output,"frames"); Set(d,"nextPoll",0L); Call(d,"Update"); var rej=Result(output,id);
  Assert((string)rej["status"]=="rejected" && ((string)rej["error"]).Contains("probe disabled"),"disabled probe answers requests with rejected");
  string dg=GeometryRequest(output,"disabled","BushnellWhittier-Pads","World/Grade Crossing/Pad"); Poll(d);
  Assert((string)GeometryResult(output,dg)["status"]=="rejected" && ((string)GeometryResult(output,dg)["error"]).Contains("probe disabled"),"disabled probe rejects a geometry request");
  string dw=WatchStart(output,"BushnellWhittier","World/Large Scenery/Alarka Signs/Speed Sign"); Poll(d);
  Assert((string)Json(output,dw,".result.json")["status"]=="rejected" && ((string)Json(output,dw,".result.json")["error"]).Contains("probe disabled") && !d.Watching,"disabled probe rejects a watch request");
  string du=UiRequest(output,"disabled","WindowManager"); Poll(d);
  Assert((string)UiResult(output,du)["status"]=="rejected" && ((string)UiResult(output,du)["error"]).Contains("probe disabled"),"disabled probe rejects a ui style request");
  string dh=HandlersRequest(output,"disabled",new JArray(T("kind","eventBus","type","Game.Events.WorldDidMoveEvent"))); Poll(d);
  Assert((string)HandlersResult(output,dh)["status"]=="rejected" && ((string)HandlersResult(output,dh)["error"]).Contains("probe disabled"),"disabled probe rejects a handlers request");
  PerformanceObserver.Targets=saved;

  // Baseline run: no product assembly loaded. Frames windows work, timed windows are rejected, identity says absent.
  PerformanceObserver.ProductAssemblies=new[]{"RailroaderScenePatcher","RailroaderScenePatcher.Core"};
  PerformanceObserver.IdentityAssemblies=new[]{"RailroaderScenePatcher","RailroaderScenePatcher.Core"};
  PerformanceObserver.Targets=saved.Concat(new[]{new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","RemovedInThisBuild","0",""}}).ToArray();
  UnityEngine.Debug.Lines.Clear(); var b=new PerformanceObserver(); b.Init(mod); b.Loaded();
  Assert(b.State=="idle" && b.DisabledReason==null && b.ProductAbsent && UnityEngine.Debug.Lines.Any(l=>l.Contains("product absent (baseline run)")),"without the product the probe starts in baseline mode instead of disabling");
  System.Threading.Thread.Sleep(30); id=Request(output,"frames"); Call(b,"CheckRequest");
  for(int i=0;i<3;i++) { UnityEngine.Time.frameCount++; Call(b,"Update"); System.Threading.Thread.Sleep(2); }
  Set(b,"deadline",0L); UnityEngine.Time.frameCount++; Call(b,"Update"); r=Result(output,id);
  var bb=(JArray)r["finalChallenge"]["runtimeBindings"];
  Assert((string)r["status"]=="complete" && ((JArray)r["frames"]).Count>=3,"baseline frames window completes");
  Assert((string)r["initialChallenge"]["product"]=="absent" && bb.Count==3 && (bool)bb[0]["absent"] && (string)bb[0]["assembly"]=="RailroaderScenePatcher" && (bool)bb[1]["absent"] && (string)bb[2]["path"]==self,"baseline identity marks the product bindings absent and keeps the probe hash");
  System.Threading.Thread.Sleep(30); id=Request(output,"timed"); Call(b,"CheckRequest"); rej=Result(output,id);
  Assert((string)rej["status"]=="rejected" && ((string)rej["error"]).Contains("product absent (baseline run)") && b.State=="idle","baseline probe rejects timed windows");
  id=Request(output,"frames"); Call(b,"CheckRequest"); Assert(b.State=="recording","a frames window still starts after a rejected timed one"); Set(b,"deadline",0L); Call(b,"Update");
  Assert((string)Result(output,id)["status"]=="complete","that window completes");
  PerformanceObserver.ProductAssemblies=new[]{"Tests","RailroaderScenePatcher.Core"};
  UnityEngine.Debug.Lines.Clear(); var half=new PerformanceObserver(); half.Init(mod); half.Loaded();
  Assert(half.State=="disabled" && half.DisabledReason.Contains("product partially loaded"),"a partially loaded product disables the probe loudly");
  PerformanceObserver.ProductAssemblies=new string[0]; PerformanceObserver.IdentityAssemblies=new string[0]; PerformanceObserver.Targets=saved;
  var normal=new PerformanceObserver(); normal.Init(mod); normal.Loaded();
  System.Threading.Thread.Sleep(30); id=Request(output,"frames"); Call(normal,"CheckRequest"); Set(normal,"deadline",0L); UnityEngine.Time.frameCount++; Call(normal,"Update");
  Assert((string)Result(output,id)["initialChallenge"]["product"]=="present" && !normal.ProductAbsent,"with the product the identity says present");
  // Last: it loads an assembly named RailroaderScenePatcher, which the baseline checks above must not see.
  HandlersTests(normal,output);
  Console.WriteLine("ALL PASS");
  return 0;
 }
 // ---- Activity watch ----
 static string WatchWrite(string output,string id,string suffix,JObject body) { string temp=Path.Combine(output,"Watch-"+id+".tmp"); File.WriteAllText(temp,body.ToString()); File.Move(temp,Path.Combine(output,"Watch-"+id+suffix)); return id; }
 static string Now()=>DateTime.UtcNow.ToString("o",System.Globalization.CultureInfo.InvariantCulture);
 static string WatchStart(string output,string scene,string path) { string id=Guid.NewGuid().ToString("N"); return WatchWrite(output,id,".request.json",new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["action"]="start",["scene"]=scene,["path"]=path}); }
 static void WatchStop(string output,string id) { WatchWrite(output,id,".stop.json",new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["action"]="stop"}); }
 static JObject Json(string output,string id,string suffix) { var f=Path.Combine(output,"Watch-"+id+suffix); return File.Exists(f)?JObject.Parse(File.ReadAllText(f)):null; }
 static void Poll(PerformanceObserver p) { Set(p,"nextWatchPoll",0L); Call(p,"Update"); }
 // One game frame: Update samples, then work by other code, then LateUpdate samples.
 static void Frame(PerformanceObserver p,Action beforeUpdate=null,Action betweenUpdateAndLate=null) { UnityEngine.Time.frameCount++; beforeUpdate?.Invoke(); Call(p,"Update"); betweenUpdateAndLate?.Invoke(); Call(p,"LateUpdate"); }
 static UnityEngine.GameObject Child(UnityEngine.GameObject parent,string name) { var g=new UnityEngine.GameObject(name); g.transform.SetParent(parent.transform); return g; }
 static void Rejected(PerformanceObserver p,string output,string label,string scene,string path,string expected) {
  UnityEngine.Debug.Lines.Clear(); string id=WatchStart(output,scene,path); Poll(p); var r=Json(output,id,".result.json");
  Assert(r!=null && (string)r["status"]=="rejected" && ((string)r["error"]).Contains(expected) && Json(output,id,".started.json")==null && !p.Watching && UnityEngine.Debug.Lines.Any(l=>l.StartsWith("ERR [GameTest PerformanceProbe] watch request")),label+" (error: "+(string)r?["error"]+")");
 }
 static void WatchTests(PerformanceObserver p,string output,string commit) {
  System.Threading.Thread.Sleep(30);
  var world=new UnityEngine.GameObject("World"); var scenery=Child(world,"Large Scenery"); var signs=Child(scenery,"Alarka Signs"); var sign=Child(signs,"Speed Sign"); Child(signs,"Other Sign");
  var dupParent=Child(scenery,"Twins"); Child(dupParent,"Twin"); Child(dupParent,"Twin");
  var hidden=Child(scenery,"Hidden"); var hiddenChild=Child(hidden,"Inside"); hidden.SetActive(false);
  UnityEngine.SceneManagement.SceneManager.Loaded.Clear();
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="BushnellWhittier",isLoaded=true,roots=new[]{world}});
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="Twice",isLoaded=true,roots=new UnityEngine.GameObject[0]});
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="Twice",isLoaded=true,roots=new UnityEngine.GameObject[0]});
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="Unloaded",isLoaded=false,roots=new[]{new UnityEngine.GameObject("World")}});

  // Paths that do not resolve to exactly one object are rejected loudly.
  Rejected(p,output,"watch rejects a path with no match","BushnellWhittier","World/Large Scenery/Alarka Signs/No Sign","resolves to 0 objects");
  Rejected(p,output,"watch rejects an ambiguous path","BushnellWhittier","World/Large Scenery/Twins/Twin","resolves to 2 objects");
  Rejected(p,output,"watch rejects an unknown scene","NoSuchScene","World","loaded scenes named 'NoSuchScene': 0");
  Rejected(p,output,"watch rejects a scene name loaded twice","Twice","World","loaded scenes named 'Twice': 2");
  Rejected(p,output,"watch ignores scenes that are not loaded","Unloaded","World","loaded scenes named 'Unloaded': 0");
  Rejected(p,output,"watch rejects an empty path segment","BushnellWhittier","World//Speed Sign","non-empty names");
  string bad=Guid.NewGuid().ToString("N"); WatchWrite(output,bad,".request.json",new JObject{["schemaVersion"]=1,["id"]=bad,["issuedUtc"]=Now(),["action"]="start",["scene"]="BushnellWhittier",["path"]="World",["extra"]=1}); Poll(p);
  Assert((string)Json(output,bad,".result.json")["status"]=="rejected" && ((string)Json(output,bad,".result.json")["error"]).Contains("fields"),"watch rejects unknown request fields");
  bad=Guid.NewGuid().ToString("N"); WatchWrite(output,bad,".request.json",new JObject{["schemaVersion"]=1,["id"]=bad,["issuedUtc"]=DateTime.UtcNow.AddSeconds(-30).ToString("o"),["action"]="start",["scene"]="BushnellWhittier",["path"]="World"}); Poll(p);
  Assert((string)Json(output,bad,".result.json")["status"]=="rejected","watch rejects a stale request");

  // An inactive object below an inactive parent resolves too.
  string hid=WatchStart(output,"BushnellWhittier","World/Large Scenery/Hidden/Inside"); Poll(p);
  var hs=Json(output,hid,".started.json"); Assert(hs!=null && (bool)hs["initialState"]["activeSelf"] && !(bool)hs["initialState"]["activeInHierarchy"],"watch resolves an object under an inactive parent");
  WatchStop(output,hid); Poll(p); Assert((string)Json(output,hid,".result.json")["status"]=="complete" && !p.Watching,"stop ends the watch");

  // Main watch: parent toggles, a transient activation within one frame and a disabled-object reapply.
  System.Threading.Thread.Sleep(30);
  string id=WatchStart(output,"BushnellWhittier","World/Large Scenery/Alarka Signs/Speed Sign"); Poll(p);
  var started=Json(output,id,".started.json");
  Assert(started!=null && (string)started["status"]=="watching" && p.Watching && (int)started["instanceId"]==sign.GetInstanceID() && (bool)started["initialState"]["activeInHierarchy"] && (string)started["initialIdentity"]["sourceCommit"]==commit,"watch starts on exactly one object and reports its state and identity");
  string other=WatchStart(output,"BushnellWhittier","World/Large Scenery/Alarka Signs/Other Sign"); Poll(p);
  Assert((string)Json(output,other,".result.json")["status"]=="rejected" && ((string)Json(output,other,".result.json")["error"]).Contains("already active"),"a second watch is rejected while one is active");
  string stranger=Guid.NewGuid().ToString("N"); WatchStop(output,stranger); Poll(p);
  Assert((string)Json(output,stranger,".stop-rejected.json")["status"]=="rejected" && Json(output,stranger,".result.json")==null && p.Watching,"stop of an unknown watch is rejected without touching the active watch");
  int first=UnityEngine.Time.frameCount+1;
  Frame(p); Frame(p);                                                  // quiet frames
  Frame(p,()=>signs.SetActive(false));                                 // parent off: hierarchy false, self true
  Frame(p); Frame(p,()=>signs.SetActive(true));                         // parent on again
  Frame(p,null,()=>sign.SetActive(false)); Frame(p,()=>sign.SetActive(true)); // off after Update, on before next Update
  Frame(p,()=>sign.SetActive(false),()=>sign.SetActive(true));          // transient: off at Update, on again by LateUpdate
  Frame(p,()=>sign.SetActive(false)); Frame(p,()=>signs.SetActive(false)); Frame(p,()=>signs.SetActive(true)); // disabled object: parent toggles never activate it
  int last=UnityEngine.Time.frameCount;
  WatchStop(output,id); Poll(p);
  var r=Json(output,id,".result.json");
  var keys=new[]{"schemaVersion","status","request","scene","path","utc","processId","observerEpoch","observerLoadId","startFrame","startUtc","endFrame","framesWatched","samplePoints","initialState","finalState","transitions","droppedTransitions","initialIdentity","finalIdentity","errors"};
  Assert(r!=null && (string)r["status"]=="complete" && r.Properties().Select(x=>x.Name).SequenceEqual(keys),"stop writes a complete result with the documented fields");
  var t=((JArray)r["transitions"]).Cast<JObject>().ToArray();
  string Row(JObject x)=>(int)x["frame"]-first+":"+(string)x["phase"]+":"+((bool)x["activeSelf"]?"S":"s")+((bool)x["activeInHierarchy"]?"H":"h");
  string got=string.Join(" ",t.Select(Row));
  Assert(got=="2:update:Sh 4:update:SH 5:late:sh 6:update:SH 7:update:sh 7:late:SH 8:update:sh","transitions carry frame, phase and both flags ("+got+")");
  Assert(t.All(x=>DateTime.TryParse((string)x["utc"],System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.RoundtripKind,out _) && x["previousActiveSelf"]!=null),"every transition has a UTC time and the previous state");
  Assert(!t.Skip(6).Any(x=>(bool)x["activeInHierarchy"] || (bool)x["activeSelf"]),"parent toggles while disabled produce no activation");
  Assert((long)r["framesWatched"]==last-first+2 && (string)r["finalIdentity"]["loadId"]==(string)r["initialIdentity"]["loadId"] && !(bool)r["finalState"]["activeSelf"],"frames counted and identity kept (framesWatched="+r["framesWatched"]+")");
  WatchStop(output,id); Poll(p); Assert((string)Json(output,id,".stop-rejected.json")["status"]=="rejected","a second stop is rejected");
  sign.SetActive(true);

  // Destroyed object: transition marked destroyed, result incomplete.
  System.Threading.Thread.Sleep(30);
  var doomed=Child(signs,"Doomed"); string dz=WatchStart(output,"BushnellWhittier","World/Large Scenery/Alarka Signs/Doomed"); Poll(p);
  Frame(p); UnityEngine.Object.Destroy(doomed); Frame(p);
  var dr=Json(output,dz,".result.json"); Assert(dr!=null && (string)dr["status"]=="incomplete" && (bool)dr["transitions"].Last()["destroyed"] && !p.Watching,"destroyed object ends the watch as incomplete");

  // World unload during a watch: incomplete result.
  System.Threading.Thread.Sleep(30);
  string uz=WatchStart(output,"BushnellWhittier","World/Large Scenery/Alarka Signs/Speed Sign"); Poll(p); Frame(p);
  p.Unloaded(); var ur=Json(output,uz,".result.json");
  Assert(ur!=null && (string)ur["status"]=="incomplete" && ur["errors"].Any(e=>((string)e).Contains("world unloaded")),"world unload ends the watch as incomplete");
  p.Loaded(); System.Threading.Thread.Sleep(30);

  // A frames window still works while a watch runs.
  string wz=WatchStart(output,"BushnellWhittier","World/Large Scenery/Alarka Signs/Speed Sign"); Poll(p);
  string fw=Request(output,"frames"); Call(p,"CheckRequest");
  Frame(p); Frame(p,()=>sign.SetActive(false)); Set(p,"deadline",0L); Frame(p);
  WatchStop(output,wz); Poll(p);
  Assert((string)Result(output,fw)["status"]=="complete" && ((JArray)Json(output,wz,".result.json")["transitions"]).Count==1,"frames window and watch run side by side");
  sign.SetActive(true);
 }
 // ---- Crossing bell audio ----
 static string AudioWrite(string output,string id,string suffix,JObject body) { string temp=Path.Combine(output,"Audio-"+id+".tmp"); File.WriteAllText(temp,body.ToString()); File.Move(temp,Path.Combine(output,"Audio-"+id+suffix)); return id; }
 static string AudioStart(string output,string scene,string path,double interval=0.1,double max=180) { string id=Guid.NewGuid().ToString("N"); return AudioWrite(output,id,".request.json",new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["action"]="start",["scene"]=scene,["path"]=path,["intervalSeconds"]=interval,["maxSeconds"]=max}); }
 static void AudioStop(string output,string id) { AudioWrite(output,id,".stop.json",new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["action"]="stop"}); }
 static JObject AudioJson(string output,string id,string suffix) { var f=Path.Combine(output,"Audio-"+id+suffix); return File.Exists(f)?JObject.Parse(File.ReadAllText(f)):null; }
 static JToken SourceAt(JArray sources,string suffix)=>sources.Single(x=>((string)x["path"]).EndsWith(suffix,StringComparison.Ordinal));
 static void AudioTests(PerformanceObserver p,string output) {
  System.Threading.Thread.Sleep(30);
  const string ctlPath="AudioWorld/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
  var world=new UnityEngine.GameObject("AudioWorld"); var scenery=Child(world,"Large Scenery"); var bryson=Child(scenery,"Bryson"); var crossing=Child(bryson,"Grade Crossing - Bryson Everett");
  var ctl=crossing.AddComponent<Track.Crossings.GradeCrossingController>(); ctl.KeyBell="crossing-bell-key";
  var native=Child(crossing,"Bell").AddComponent<UnityEngine.AudioSource>(); native.clip=new UnityEngine.AudioClip{name="uss-teardrop"};
  var wrapper=Child(crossing,"CrankyAnt Scene Patcher equipment bell-1"); var added=Child(wrapper,"Bell player").AddComponent<UnityEngine.AudioSource>(); added.clip=new UnityEngine.AudioClip{name="uss-teardrop"};
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="AudioScene",isLoaded=true,roots=new[]{world}});

  // Paths without a crossing controller, and intervals out of range, are rejected.
  string r1=AudioStart(output,"AudioScene","AudioWorld/Large Scenery/Bryson/Grade Crossing - Bryson Everett/Bell"); Poll(p);
  Assert(((string)AudioJson(output,r1,".result.json")["status"])=="rejected" && ((string)AudioJson(output,r1,".result.json")["error"]).Contains("has no Track.Crossings.GradeCrossingController"),"audio rejects a path without a crossing controller");
  string r2=AudioStart(output,"AudioScene",ctlPath,0.01); Poll(p);
  Assert(((string)AudioJson(output,r2,".result.json")["error"]).Contains("intervalSeconds"),"audio rejects an interval below 0.05 s");

  // A passage: the native bell and the added bell play in turn, one sample per scripted state.
  System.Threading.Thread.Sleep(30);
  string id=AudioStart(output,"AudioScene",ctlPath); Poll(p);
  var started=AudioJson(output,id,".started.json");
  Assert(started!=null && (string)started["status"]=="capturing" && (string)started["controllerPath"]==ctlPath && (string)started["samplesFile"]=="Audio-"+id+".samples.jsonl","audio capture starts on the crossing controller");
  Set(p,"nextAudioTicks",long.MaxValue);
  string second=AudioStart(output,"AudioScene",ctlPath); Poll(p);
  Assert(((string)AudioJson(output,second,".result.json")["error"]).Contains("already active"),"a second audio capture is rejected while one runs");
  ctl.SignalBell=true; native.isPlaying=true; added.isPlaying=false;
  Set(p,"nextAudioTicks",0L); Frame(p);
  Set(p,"nextAudioTicks",0L); Frame(p,()=>{ added.isPlaying=true; });
  Set(p,"nextAudioTicks",0L); Frame(p,()=>{ native.isPlaying=false; added.isPlaying=false; ctl.SignalBell=false; });
  AudioStop(output,id); Poll(p);
  var result=AudioJson(output,id,".result.json");
  Assert(result!=null && (string)result["status"]=="complete" && (string)result["endReason"]=="stop request" && (int)result["samples"]==3 && !p.Capturing,"stop ends the capture with three samples");
  var rows=File.ReadAllLines(Path.Combine(output,"Audio-"+id+".samples.jsonl")).Select(l=>JObject.Parse(l)).ToArray();
  Assert(rows.Length==3 && (bool)rows[0]["signalBell"] && (string)rows[0]["keyBell"]=="crossing-bell-key" && (double)rows[0]["t"]>=0 && (int)rows[0]["frame"]>0,"samples carry the controller bell state, its key and a timestamp");
  var s0=(JArray)rows[0]["sources"]; var s1=(JArray)rows[1]["sources"]; var s2=(JArray)rows[2]["sources"];
  Assert(SourceAt(s0,"/Bell")["wrapper"].Type==JTokenType.Null && (string)SourceAt(s1,"/Bell player")["wrapper"]=="AudioWorld/Large Scenery/Bryson/Grade Crossing - Bryson Everett/CrankyAnt Scene Patcher equipment bell-1" && (string)SourceAt(s1,"/Bell player")["clip"]=="uss-teardrop","native and added sources are told apart by their wrapper");
  Assert((bool)SourceAt(s0,"/Bell")["isPlaying"] && !(bool)SourceAt(s0,"/Bell player")["isPlaying"] && (bool)SourceAt(s1,"/Bell player")["isPlaying"] && !(bool)SourceAt(s2,"/Bell")["isPlaying"] && !(bool)rows[2]["signalBell"],"isPlaying per sample follows the scripted passage");

  // maxSeconds ends a capture as complete without a stop request.
  System.Threading.Thread.Sleep(30);
  string mz=AudioStart(output,"AudioScene",ctlPath,0.1,5); Poll(p);
  Set(p,"audioEndTicks",0L); Frame(p);
  var mr=AudioJson(output,mz,".result.json");
  Assert(mr!=null && (string)mr["status"]=="complete" && (string)mr["endReason"]=="max duration" && !p.Capturing,"maxSeconds ends the capture as complete");

  // A world unload during a capture ends it as incomplete; a stop after that is rejected.
  System.Threading.Thread.Sleep(30);
  string uz=AudioStart(output,"AudioScene",ctlPath); Poll(p); Frame(p);
  p.Unloaded(); var ur=AudioJson(output,uz,".result.json");
  Assert(ur!=null && (string)ur["status"]=="incomplete" && (string)ur["endReason"]=="world unloaded" && (int)ur["samples"]>=1 && ur["errors"].Any(e=>((string)e).Contains("world unloaded")),"world unload ends a capture as incomplete");
  p.Loaded();
  AudioStop(output,uz); Poll(p);
  Assert(AudioJson(output,uz,".stop-rejected.json")!=null && (string)AudioJson(output,uz,".stop-rejected.json")["status"]=="rejected","a stop after the capture ended is rejected");
  UnityEngine.SceneManagement.SceneManager.Loaded.RemoveAll(x=>x.name=="AudioScene");
 }
 // ---- Geometry snapshot ----
 static string GeometryWrite(string output,string id,JObject body) { string temp=Path.Combine(output,"Geometry-"+id+".tmp"); File.WriteAllText(temp,body.ToString()); File.Move(temp,Path.Combine(output,"Geometry-"+id+".request.json")); return id; }
 static string GeometryRequest(string output,string phase,string scene,string path,string id=null) { id=id ?? Guid.NewGuid().ToString("N"); System.Threading.Thread.Sleep(2); return GeometryWrite(output,id,new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["phase"]=phase,["scene"]=scene,["path"]=path}); }
 static JObject GeometryResult(string output,string id) { var f=Path.Combine(output,"Geometry-"+id+".result.json"); return File.Exists(f)?JObject.Parse(File.ReadAllText(f)):null; }
 static JObject Snapshot(PerformanceObserver p,string output,string phase,string path="World/Grade Crossing/Pad") { string id=GeometryRequest(output,phase,"BushnellWhittier-Pads",path); Poll(p); return GeometryResult(output,id); }
 static string VertexHash(UnityEngine.Vector3[] vs) { var bytes=new List<byte>(); foreach(var v in vs) foreach(var f in new[]{v.x,v.y,v.z}) bytes.AddRange(BitConverter.GetBytes(f)); using(var h=System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes.ToArray())).Replace("-",""); }
 static UnityEngine.Vector3 V3(float x,float y,float z)=>new UnityEngine.Vector3(x,y,z);
 static UnityEngine.GameObject CurveMesh(UnityEngine.Transform container,UnityEngine.Vector3[] vertices,out UnityEngine.MeshRenderer renderer,bool readable=true) {
  var g=Child(container.gameObject,"Curve Mesh"); g.transform.position=container.position;
  var mesh=new UnityEngine.Mesh{name="Pad",data=vertices,readable=readable,bounds=new UnityEngine.Bounds(V3(0,0.1f,0),V3(4,0.1f,2))};
  g.AddComponent<UnityEngine.MeshFilter>().sharedMesh=mesh;
  renderer=g.AddComponent<UnityEngine.MeshRenderer>(); renderer.bounds=new UnityEngine.Bounds(container.position+V3(0,0.1f,0),V3(4,0.1f,2));
  return g;
 }
 static bool Vec(JToken a,float x,float y,float z)=>a is JArray v && v.Count==3 && Math.Abs((float)v[0]-x)<1e-4 && Math.Abs((float)v[1]-y)<1e-4 && Math.Abs((float)v[2]-z)<1e-4;
 static void GeometryTests(PerformanceObserver p,string output,string commit) {
  System.Threading.Thread.Sleep(30);
  // A crossing pad as native generation leaves it: builder on the pad, mesh container child, generated "Curve Mesh".
  var world=new UnityEngine.GameObject("World"); var crossing=Child(world,"Grade Crossing");
  var pad=Child(crossing,"Pad"); pad.transform.position=V3(100,529,200);
  var container=Child(pad,"Mesh"); container.transform.position=pad.transform.position;
  var before=new[]{V3(0,0,0),V3(1,0,0),V3(0,0,1)};
  var curve=CurveMesh(container.transform,before,out var renderer);
  var builder=pad.AddComponent<Track.TrackCurveMeshBuilder>();
  var manager=new Helpers.Culling.CullingManager();
  var token=manager.Add(pad.transform.position+V3(0,0.1f,0),4.5f,2);
  builder.Setup(container.transform,new UnityEngine.Renderer[]{renderer},token,V3(0,0.1f,0),4.5f);
  var twins=Child(crossing,"Twin"); Child(crossing,"Twin");
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="BushnellWhittier-Pads",isLoaded=true,roots=new[]{world}});
  int reads=UnityEngine.MeshFilter.InstanceReads, writes=UnityEngine.Renderer.EnabledWrites;

  var r1=Snapshot(p,output,"before");
  var keys=new[]{"schemaVersion","status","request","scene","path","utc","frame","processId","observerEpoch","observerLoadId","object","childCount","nodeCount","truncated","nodes","culling","identity","errors"};
  Assert(r1!=null && (string)r1["status"]=="complete" && r1.Properties().Select(x=>x.Name).SequenceEqual(keys),"geometry snapshot completes with the documented fields");
  var paths=string.Join(",",r1["nodes"].Select(n=>(string)n["path"]));
  Assert(paths=="World/Grade Crossing/Pad,World/Grade Crossing/Pad/Mesh,World/Grade Crossing/Pad/Mesh/Curve Mesh" && (int)r1["childCount"]==1 && (int)r1["nodes"][1]["childCount"]==1,"snapshot lists the object and its generated children ("+paths+")");
  var mf=r1["nodes"][2]["meshFilters"][0];
  Assert((int)mf["vertexCount"]==3 && (string)mf["vertexSha256"]==VertexHash(before) && (bool)mf["isReadable"],"vertex count and SHA-256 of local vertex positions");
  var rd=r1["nodes"][2]["renderers"][0];
  Assert((string)rd["component"]=="UnityEngine.MeshRenderer" && Vec(rd["worldBoundsCenter"],100,529.1f,200) && Vec(rd["worldBoundsExtents"],4,0.1f,2) && (bool)rd["enabled"],"renderer world bounds");
  var c1=r1["culling"][0];
  Assert((string)c1["component"]=="Track.TrackCurveMeshBuilder" && (string)c1["meshContainer"]=="World/Grade Crossing/Pad/Mesh" && (string)c1["generatedRenderers"][0]=="World/Grade Crossing/Pad/Mesh/Curve Mesh","builder found through its CurveMeshBuilderBase base type");
  var t1=c1["token"];
  Assert(Vec(c1["boundsCenterLocal"],0,0.1f,0) && (float)c1["boundsRadius"]==4.5f && Vec(t1["sphereCenter"],100,529.1f,200) && (float)t1["sphereRadius"]==4.5f && (int)t1["index"]==2 && (string)t1["manager"]=="Scenery" && (bool)t1["aligned"] && !(bool)t1["pendingUpdate"] && !(bool)t1["isRemoved"],"culling sphere as the native token holds it");
  Assert((string)r1["identity"]["sourceCommit"]==commit && (string)r1["request"]["phase"]=="before","identity block and phase recorded");

  // Rebind: native Generate replaced the child, moved the sphere and the adapter queued the token.
  UnityEngine.Object.Destroy(curve); curve.transform.SetParent(null);
  var after=new[]{V3(0,0,0),V3(2,0,0),V3(0,0,2),V3(2,0,2),V3(1,0,3)};
  var curve2=CurveMesh(container.transform,after,out var renderer2);
  builder.Setup(container.transform,new UnityEngine.Renderer[]{renderer2},token,V3(1,0.1f,1),5.5f);
  manager._spheres[2]=new UnityEngine.BoundingSphere(pad.transform.position+V3(1,0.1f,1),5.5f); manager._needsUpdate.Add(token);
  var r2=Snapshot(p,output,"after");
  var mf2=r2["nodes"][2]["meshFilters"][0]; var t2=r2["culling"][0]["token"];
  Assert((int)mf2["vertexCount"]==5 && (string)mf2["vertexSha256"]==VertexHash(after) && (string)mf2["vertexSha256"]!=(string)mf["vertexSha256"] && (int)r2["nodes"][2]["instanceId"]!=(int)r1["nodes"][2]["instanceId"],"rebind shows a new child with new geometry");
  Assert(Vec(t2["sphereCenter"],101,529.1f,201) && (float)t2["sphereRadius"]==5.5f && (bool)t2["aligned"] && (bool)t2["pendingUpdate"],"rebind shows the moved sphere and the queued token");

  // A sphere the manager did not move is reported as misaligned, with deltas.
  manager._spheres[2]=new UnityEngine.BoundingSphere(pad.transform.position+V3(0,0.1f,0),4.5f);
  var r3=Snapshot(p,output,"stale"); var t3=r3["culling"][0]["token"];
  Assert(!(bool)t3["aligned"] && Math.Abs((float)t3["centerDelta"]-Math.Sqrt(2))<1e-3 && Math.Abs((float)t3["radiusDelta"]-1)<1e-4,"stale culling sphere reported as misaligned with deltas");

  // Restore: the original geometry gives the original hash again.
  UnityEngine.Object.Destroy(curve2); curve2.transform.SetParent(null);
  var curve3=CurveMesh(container.transform,before,out var renderer3);
  builder.Setup(container.transform,new UnityEngine.Renderer[]{renderer3},token,V3(0,0.1f,0),4.5f); manager._needsUpdate.Clear();
  var r4=Snapshot(p,output,"restored");
  Assert((string)r4["nodes"][2]["meshFilters"][0]["vertexSha256"]==VertexHash(before) && Vec(r4["culling"][0]["token"]["sphereCenter"],100,529.1f,200) && (bool)r4["culling"][0]["token"]["aligned"],"restored geometry and sphere match the before snapshot");

  // Read-only: no MeshFilter.mesh instantiation, no renderer writes, no state change.
  Assert(UnityEngine.MeshFilter.InstanceReads==reads && UnityEngine.Renderer.EnabledWrites==writes && renderer3.enabled && pad.activeSelf && container.activeSelf,"snapshots never instantiate meshes or change renderers or objects");

  // Non-readable mesh: no vertex read, hash null.
  var hidden=Child(crossing,"Unreadable"); int vreads=UnityEngine.Mesh.VertexReads; CurveMesh(hidden.transform,before,out _,readable:false);
  var r5=Snapshot(p,output,"unreadable","World/Grade Crossing/Unreadable"); var mf5=r5["nodes"][1]["meshFilters"][0];
  Assert(!(bool)mf5["isReadable"] && mf5["vertexSha256"].Type==JTokenType.Null && (int)mf5["vertexCount"]==3 && UnityEngine.Mesh.VertexReads==vreads && r5["culling"].Count()==0,"unreadable mesh is reported without reading vertices; no builder means no culling entry");

  // Mesh container outside the object's subtree is included; a removed token and a missing token are reported.
  var outside=Child(world,"Detached Container"); var pad2=Child(crossing,"Pad Outside"); pad2.transform.position=V3(5,5,5);
  CurveMesh(outside.transform,before,out var renderer4);
  var builder2=pad2.AddComponent<Track.TrackCurveMeshBuilder>(); var removed=manager.Add(V3(5,5,5),1,3); removed.IsRemoved=true;
  builder2.Setup(outside.transform,new UnityEngine.Renderer[]{renderer4},removed,V3(0,0,0),1);
  var r6=Snapshot(p,output,"outside","World/Grade Crossing/Pad Outside");
  Assert(string.Join(",",r6["nodes"].Select(n=>(string)n["path"]))=="World/Grade Crossing/Pad Outside,World/Detached Container,World/Detached Container/Curve Mesh" && (bool)r6["culling"][0]["token"]["isRemoved"],"mesh container outside the subtree is included; removed token reported");
  builder2.Setup(outside.transform,null,null,V3(0,0,0),0);
  var r7=Snapshot(p,output,"no-token","World/Grade Crossing/Pad Outside");
  Assert((string)r7["status"]=="complete" && r7["culling"][0]["token"].Type==JTokenType.Null && r7["culling"][0]["generatedRenderers"].Type==JTokenType.Null,"pad without token or generated renderers is reported as such");
  var stale=manager.Add(V3(0,0,0),1,7); stale.Index=99; builder2.Setup(outside.transform,null,stale,V3(0,0,0),1);
  var r8=Snapshot(p,output,"bad-index","World/Grade Crossing/Pad Outside");
  Assert(((string)r8["culling"][0]["token"]["sphereError"]).Contains("outside _spheres"),"token index outside the manager's spheres is reported");

  // Rejections.
  foreach(var c in new[]{new[]{"World/Grade Crossing/Twin","resolves to 2 objects"},new[]{"World/Grade Crossing/Nothing","resolves to 0 objects"}}) {
   UnityEngine.Debug.Lines.Clear(); var r=Snapshot(p,output,"reject",c[0]);
   Assert((string)r["status"]=="rejected" && ((string)r["error"]).Contains(c[1]) && UnityEngine.Debug.Lines.Any(l=>l.StartsWith("ERR [GameTest PerformanceProbe] geometry request")),"geometry rejects a path that "+c[1]);
  }
  string bad=GeometryRequest(output,"Bad Phase","BushnellWhittier-Pads","World/Grade Crossing/Pad"); Poll(p);
  Assert((string)GeometryResult(output,bad)["status"]=="rejected","geometry rejects an invalid phase");
  bad=Guid.NewGuid().ToString("N"); GeometryWrite(output,bad,new JObject{["schemaVersion"]=1,["id"]=bad,["issuedUtc"]=Now(),["phase"]="x",["scene"]="BushnellWhittier-Pads",["path"]="World/Grade Crossing/Pad",["write"]=true}); Poll(p);
  Assert(((string)GeometryResult(output,bad)["error"]).Contains("fields"),"geometry rejects unknown request fields");
  string first=(string)r1["request"]["id"]; var original=File.ReadAllText(Path.Combine(output,"Geometry-"+first+".result.json"));
  UnityEngine.Debug.Lines.Clear(); GeometryRequest(output,"replay","BushnellWhittier-Pads","World/Grade Crossing/Pad",first); Poll(p);
  Assert(File.ReadAllText(Path.Combine(output,"Geometry-"+first+".result.json"))==original && !File.Exists(Path.Combine(output,"Geometry-"+first+".request.json")) && UnityEngine.Debug.Lines.Any(l=>l.Contains("replayed")),"a replayed id is refused and leaves the earlier result intact");
 }
 // ---- UI style capture ----
 static string UiWrite(string output,string id,JObject body) { string temp=Path.Combine(output,"UiStyle-"+id+".tmp"); File.WriteAllText(temp,body.ToString()); File.Move(temp,Path.Combine(output,"UiStyle-"+id+".request.json")); return id; }
 static string UiRequest(string output,string phase,string root,string id=null) { id=id ?? Guid.NewGuid().ToString("N"); System.Threading.Thread.Sleep(2); return UiWrite(output,id,new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["phase"]=phase,["root"]=root}); }
 static JObject UiResult(string output,string id) { var f=Path.Combine(output,"UiStyle-"+id+".result.json"); return File.Exists(f)?JObject.Parse(File.ReadAllText(f)):null; }
 static JObject Capture(PerformanceObserver p,string output,string phase,string root) { string id=UiRequest(output,phase,root); Poll(p); return UiResult(output,id); }
 static UnityEngine.GameObject Ui(UnityEngine.GameObject parent,string name,float x,float y,float w,float h) {
  var g=new UnityEngine.GameObject(name,typeof(UnityEngine.RectTransform)); if(parent!=null) g.transform.SetParent(parent.transform);
  var rt=(UnityEngine.RectTransform)g.transform; rt.corners=new[]{V3(x,y,0),V3(x,y+h,0),V3(x+w,y+h,0),V3(x+w,y,0)}; rt.rect=new UnityEngine.Rect(w,h); return g;
 }
 static UnityEngine.Color C(float r,float g,float b,float a)=>new UnityEngine.Color(r,g,b,a);
 static bool Nums(JToken t,params float[] v)=>t is JArray a && a.Count==v.Length && a.Select((x,i)=>Math.Abs((float)x-v[i])<1e-3).All(x=>x);
 static TMPro.TextMeshProUGUI Label(UnityEngine.GameObject parent,string text,string font,float size,UnityEngine.Color color,float inherited=1) {
  var g=Ui(parent,"Label",0,0,10,10); var t=g.AddComponent<TMPro.TextMeshProUGUI>(); t.text=text; t.font=new TMPro.TMP_FontAsset{name=font}; t.fontSize=size; t.Tint(color); t.alignment=TMPro.TextAlignmentOptions.Center;
  g.AddComponent<UnityEngine.CanvasRenderer>().inheritedAlpha=inherited; return t;
 }
 // ---- Event handlers ----
 static string HandlersRequest(string output,string phase,JArray targets,string id=null,string issued=null) { id=id ?? Guid.NewGuid().ToString("N"); System.Threading.Thread.Sleep(2); var body=new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=issued ?? Now(),["phase"]=phase,["targets"]=targets}; string temp=Path.Combine(output,"Handlers-"+id+".tmp"); File.WriteAllText(temp,body.ToString()); File.Move(temp,Path.Combine(output,"Handlers-"+id+".request.json")); return id; }
 static JObject HandlersResult(string output,string id) { var f=Path.Combine(output,"Handlers-"+id+".result.json"); return File.Exists(f)?JObject.Parse(File.ReadAllText(f)):null; }
 static JObject Handlers(PerformanceObserver p,string output,string phase,params JObject[] targets) { var id=HandlersRequest(output,phase,new JArray(targets)); Poll(p); return HandlersResult(output,id); }
 static JObject T(params string[] kv) { var o=new JObject(); for(int i=0;i<kv.Length;i+=2) o[kv[i]]=kv[i+1]; return o; }
 // Handlers whose method lives in an assembly named RailroaderScenePatcher, as the product's do.
 static Type PatcherMethods() {
  var ab=AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName("RailroaderScenePatcher"),System.Reflection.Emit.AssemblyBuilderAccess.Run);
  var tb=ab.DefineDynamicModule("RailroaderScenePatcher").DefineType("RailroaderScenePatcher.PatcherHandlers",TypeAttributes.Public|TypeAttributes.Class|TypeAttributes.Abstract|TypeAttributes.Sealed);
  void M(string n,params Type[] ps) { tb.DefineMethod(n,MethodAttributes.Public|MethodAttributes.Static,typeof(void),ps).GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret); }
  M("TileBuilt",typeof(int)); M("Changed"); M("Shown",typeof(bool)); M("Resized",typeof(UnityEngine.Vector2)); M("WorldMoved",typeof(Game.Events.WorldDidMoveEvent));
  return tb.CreateType();
 }
 // A second product assembly (RailroaderScenePatcher.Core) and a look-alike that is not the patcher.
 static Type DynamicType(string assembly,string type,params string[] methods) {
  var ab=AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName(assembly),System.Reflection.Emit.AssemblyBuilderAccess.Run);
  var tb=ab.DefineDynamicModule(assembly).DefineType(type,TypeAttributes.Public|TypeAttributes.Class|TypeAttributes.Abstract|TypeAttributes.Sealed);
  foreach(var n in methods) tb.DefineMethod(n,MethodAttributes.Public|MethodAttributes.Static,typeof(void),Type.EmptyTypes).GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
  return tb.CreateType();
 }
 static D Patcher<D>(Type t,string n) where D:class=>(D)(object)Delegate.CreateDelegate(typeof(D),t.GetMethod(n));
 static FieldInfo Backing(Type t,string n)=>t.GetField(n,BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic);
 static void Add(object source,string field,Delegate d) { var f=Backing(source.GetType(),field); f.SetValue(source,Delegate.Combine((Delegate)f.GetValue(source),d)); }
 static void HandlersTests(PerformanceObserver p,string output) {
  System.Threading.Thread.Sleep(30);
  var pm=PatcherMethods(); var scene=new UnityEngine.SceneManagement.Scene{name="Test"};
  UnityEngine.GameObject Go(string n) { var g=new UnityEngine.GameObject(n){scene=scene}; return g; }
  // Two MapManagers alive: the previous one keeps only a game handler, the current one also holds the patcher's.
  var oldMm=Go("Map Manager (old)").AddComponent<Map.Runtime.MapManager>(); var mm=Go("Map Manager").AddComponent<Map.Runtime.MapManager>(); Map.Runtime.MapManager.Use(mm);
  Add(oldMm,"OnTileBuilt",new Action<int>(x=>{})); Add(mm,"OnTileBuilt",new Action<int>(x=>{})); Add(mm,"OnTileBuilt",Patcher<Action<int>>(pm,"TileBuilt"));
  var mc=new Game.Diagnostics.MessageCollector(); Game.Diagnostics.MessageCollector.Shared=mc; Add(mc,"OnMessageAdded",new Action<string>(x=>{}));
  var ec=Go("Map Editor").AddComponent<Game.MapEditor.MapEditorController>(); Game.MapEditor.MapEditorController.Shared=ec;
  var inner=Patcher<Action>(pm,"Changed"); Add(ec.MapEditor.UndoManager,"DidChange",new Action(()=>inner()));
  var other=Go("Other Window").AddComponent<UI.Windows.Window>(); var panel=Go("Scene Patcher Window").AddComponent<UI.Windows.Window>();
  Add(panel,"OnShownDidChange",Patcher<Action<bool>>(pm,"Shown")); Add(panel,"OnDidResize",Patcher<Action<UnityEngine.Vector2>>(pm,"Resized")); Add(other,"OnShownDidChange",new Action<bool>(b=>{}));
  var gizmo=Go("Gizmo").AddComponent<RailroaderScenePatcher.World.GizmoController>(); var avatar=Go("Avatar").AddComponent<UnityEngine.MonoBehaviour>();
  EventBetter.Clear();
  EventBetter.Add(typeof(Game.Events.WorldDidMoveEvent),avatar,new Action<Game.Events.WorldDidMoveEvent>(e=>{}));
  EventBetter.Add(typeof(Game.Events.WorldDidMoveEvent),gizmo,Patcher<Action<Game.Events.WorldDidMoveEvent>>(pm,"WorldMoved"));
  EventBetter.Add(typeof(Game.Events.WorldDidMoveEvent),null,null);
  EventBetter.Add(typeof(Game.Events.WorldDidMoveEvent),EventBetter.Store,new Action<Game.Events.WorldDidMoveEvent>(e=>{}));

  var r=Handlers(p,output,"reload-1",
   T("label","map manager","kind","static","type","Map.Runtime.MapManager","path","_instance","member","OnTileBuilt"),
   T("kind","objects","type","Map.Runtime.MapManager","member","OnTileBuilt"),
   T("kind","static","type","Game.Diagnostics.MessageCollector","path","Shared","member","OnMessageAdded"),
   T("kind","static","type","Game.Diagnostics.MessageCollector","path","Shared","member","OnMessageUpdated"),
   T("kind","static","type","Game.MapEditor.MapEditorController","path","Shared.MapEditor.UndoManager","member","DidChange"),
   T("kind","objects","type","UI.Windows.Window","pathContains","Scene Patcher","member","OnShownDidChange"),
   T("kind","objects","type","UI.Windows.Window","pathContains","Scene Patcher","member","OnDidResize"),
   T("kind","eventBus","type","Game.Events.WorldDidMoveEvent"));
  var rows=(JArray)r["targets"];
  Assert((string)r["status"]=="complete" && (int)r["failedTargets"]==0 && rows.Count==8 && (string)r["phase"]=="reload-1" && r["identity"]!=null,"handlers request answers every target","status="+(string)r["status"]);
  var cur=rows[0]["sources"][0];
  Assert((string)rows[0]["label"]=="map manager" && (int)cur["sourceInstanceId"]==mm.GetInstanceID() && (int)cur["handlerCount"]==2 && (int)cur["patcherHandlerCount"]==1 && (string)cur["field"]=="Map.Runtime.MapManager.OnTileBuilt" && (bool)cur["sourceAlive"],"static chain reads the current MapManager's OnTileBuilt: 2 handlers, 1 patcher, with its instance id");
  var ph=cur["handlers"].Single(h=>(string)h["assembly"]=="RailroaderScenePatcher");
  Assert((string)ph["declaringType"]=="RailroaderScenePatcher.PatcherHandlers" && (string)ph["method"]=="TileBuilt" && ph["targetType"].Type==JTokenType.Null && (string)ph["effectiveAssembly"]=="RailroaderScenePatcher","handler row names declaring type, assembly, method and a null target");
  var both=(JArray)rows[1]["sources"];
  Assert(both.Count==2 && both.Single(x=>(int)x["sourceInstanceId"]==oldMm.GetInstanceID())["patcherHandlerCount"].Value<int>()==0 && both.Single(x=>(int)x["sourceInstanceId"]==mm.GetInstanceID())["patcherHandlerCount"].Value<int>()==1 && (string)both[0]["location"]!=null,"objects target lists every live MapManager: previous 0 patcher, current 1");
  Assert((int)rows[2]["sources"][0]["handlerCount"]==1 && (int)rows[2]["sources"][0]["patcherHandlerCount"]==0 && (int)rows[3]["sources"][0]["handlerCount"]==0 && (int)rows[2]["sources"][0]["sourceInstanceId"]==System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mc) && rows[2]["sources"][0]["sourceAlive"]==null,"MessageCollector: game handler only, empty event is 0, plain-object id is RuntimeHelpers.GetHashCode");
  var undo=rows[4]["sources"][0]; var wrap=undo["handlers"][0];
  Assert((int)undo["patcherHandlerCount"]==1 && (string)wrap["assembly"]=="Tests" && (string)wrap["effectiveAssembly"]=="RailroaderScenePatcher" && (string)wrap["wraps"][0]["method"]=="Changed","a closure around a patcher delegate is unwrapped and counted as the patcher's (UndoManager.DidChange through Shared.MapEditor.UndoManager)");
  Assert((int)rows[5]["sourceCount"]==1 && (string)rows[5]["sources"][0]["location"]=="Scene Patcher Window" && (int)rows[5]["sources"][0]["patcherHandlerCount"]==1 && (int)rows[6]["sources"][0]["patcherHandlerCount"]==1,"pathContains picks the panel window; OnShownDidChange and OnDidResize hold 1 patcher handler each");
  var bus=rows[7]["eventBus"];
  Assert((bool)bus["entry"] && (int)bus["subscriberCount"]==3 && (int)bus["nulledSlots"]==1 && (int)bus["listenerTypes"]["RailroaderScenePatcher.World.GizmoController"]==1 && (int)bus["patcherHandlerCount"]==1 && bus["subscribers"].Any(x=>(string)x["listener"]=="manual") && bus["subscribers"].Any(x=>(int?)x["listenerInstanceId"]==gizmo.GetInstanceID() && (bool)x["listenerAlive"]),"EventBus WorldDidMoveEvent: GizmoController listener counted, manual and nulled slots reported");
  EventBetter.Clear();
  r=Handlers(p,output,"after-drag",T("kind","eventBus","type","Game.Events.WorldDidMoveEvent"));
  Assert((bool)r["targets"][0]["eventBus"]["entry"]==false && (int)r["targets"][0]["eventBus"]["subscriberCount"]==0 && (int)r["targets"][0]["eventBus"]["listenerTypes"].Count()==0,"no EventBus entry for the type reports 0 subscribers");

  // The editor preset reaches the panel's native window through ScenePatchWindow.NativeWindow (an internal property).
  var spw=Go("RailroaderScenePatcher.UI.Window.ScenePatchWindow"); var spwWin=spw.AddComponent<UI.Windows.Window>(); spw.AddComponent<RailroaderScenePatcher.UI.Window.ScenePatchWindow>(); Add(spwWin,"OnDidResize",Patcher<Action<UnityEngine.Vector2>>(pm,"Resized"));
  r=Handlers(p,output,"panel",T("kind","objects","type","RailroaderScenePatcher.UI.Window.ScenePatchWindow","path","NativeWindow","member","OnDidResize"));
  Assert((int)r["targets"][0]["sourceCount"]==1 && (string)r["targets"][0]["sources"][0]["sourceType"]=="UI.Windows.Window" && (int)r["targets"][0]["sources"][0]["sourceInstanceId"]==spwWin.GetInstanceID() && (int)r["targets"][0]["sources"][0]["patcherHandlerCount"]==1,"objects target follows an instance chain (ScenePatchWindow.NativeWindow) to the native Window");
  // RailroaderScenePatcher.Core counts as the patcher (PatchEditingSession.HistoryChanged on UndoManager.DidChange); a
  // look-alike assembly name does not.
  var core=DynamicType("RailroaderScenePatcher.Core","RailroaderScenePatcher.Core.Editing.PatchEditingSession","HistoryChanged");
  var lookalike=DynamicType("RailroaderScenePatcherTools","RailroaderScenePatcherTools.Other","Changed");
  var undo2=new Core.UndoManager(); UndoTarget=undo2;
  Add(undo2,"DidChange",Patcher<Action>(core,"HistoryChanged")); Add(undo2,"DidChange",Patcher<Action>(lookalike,"Changed")); Add(undo2,"DidChange",Wrap(Patcher<Action>(core,"HistoryChanged")));
  r=Handlers(p,output,"core",T("kind","static","type","Test","path","UndoTarget","member","DidChange"));
  var cs2=r["targets"][0]["sources"][0];
  Assert((int)cs2["handlerCount"]==3 && (int)cs2["patcherHandlerCount"]==2 && cs2["handlers"].Count(h=>(string)h["assembly"]=="RailroaderScenePatcher.Core" && (string)h["declaringType"]=="RailroaderScenePatcher.Core.Editing.PatchEditingSession" && (string)h["method"]=="HistoryChanged")==1 && (string)cs2["handlers"][2]["effectiveAssembly"]=="RailroaderScenePatcher.Core","RailroaderScenePatcher.Core handlers count as patcher, direct and wrapped; RailroaderScenePatcherTools does not","patcher="+(int)cs2["patcherHandlerCount"]);
  Assert(PerformanceObserver.IsPatcherAssembly("RailroaderScenePatcher") && PerformanceObserver.IsPatcherAssembly("RailroaderScenePatcher.Core") && !PerformanceObserver.IsPatcherAssembly("RailroaderScenePatcherTools") && !PerformanceObserver.IsPatcherAssembly(null),"patcher assembly rule: the name or a name starting with 'RailroaderScenePatcher.'");
  // Per-target errors leave the other targets intact.
  var cs=new CustomEventSource(); Game.Diagnostics.MessageCollector.Shared=null;
  r=Handlers(p,output,"errors",
   T("kind","static","type","Map.Runtime.MapManager","path","_instance","member","OnTileBuiltRenamed"),
   T("kind","static","type","Game.Diagnostics.MessageCollector","path","Shared","member","OnMessageAdded"),
   T("kind","static","type","No.Such.Type","path","Shared","member","X"),
   T("kind","static","type","Map.Runtime.MapManager","path","_instance","member","OnTileBuilt"));
  rows=(JArray)r["targets"];
  Assert((string)r["status"]=="incomplete" && (int)r["failedTargets"]==3 && ((string)rows[0]["error"]).Contains("no field OnTileBuiltRenamed and no event OnTileBuiltRenamed") && ((string)rows[1]["error"]).Contains("Shared is null") && ((string)rows[2]["error"]).Contains("0 loaded types") && rows[3]["error"]==null && (int)rows[3]["sources"][0]["patcherHandlerCount"]==1,"missing member, null source and unknown type are per-target errors; the rest is still read",string.Join(" | ",rows.Select(x=>(string)x["error"])));
  Game.MapEditor.MapEditorController.Shared=null;
  r=Handlers(p,output,"errors-2",T("kind","static","type","Game.MapEditor.MapEditorController","path","Shared.MapEditor.UndoManager","member","DidChange"));
  Assert(((string)r["targets"][0]["error"]).Contains("Game.MapEditor.MapEditorController.Shared is null"),"a null link in a chain names where it broke",(string)r["targets"][0]["error"]);
  // A custom add/remove event needs its backing field; scene targets resolve a component by type.
  var root=new UnityEngine.GameObject("Root"); var holder=new UnityEngine.GameObject("Holder"); holder.transform.SetParent(root.transform); var win=holder.AddComponent<UI.Windows.Window>(); Add(win,"OnDidResize",Patcher<Action<UnityEngine.Vector2>>(pm,"Resized"));
  UnityEngine.SceneManagement.SceneManager.Loaded.Add(new UnityEngine.SceneManagement.Scene{name="HandlersScene",isLoaded=true,roots=new[]{root}});
  Game.Diagnostics.MessageCollector.Shared=mc;
  Map.Runtime.MapManager.Use(mm);
  r=Handlers(p,output,"custom",
   T("kind","scene","scene","HandlersScene","path","Root/Holder","component","UI.Windows.Window","member","OnDidResize"),
   T("kind","scene","scene","HandlersScene","path","Root/Missing","component","UI.Windows.Window","member","OnDidResize"));
  Assert((int)r["targets"][0]["sources"][0]["patcherHandlerCount"]==1 && (string)r["targets"][0]["sources"][0]["location"]=="Root/Holder" && ((string)r["targets"][1]["error"]).Contains("resolves to 0 objects"),"scene target resolves path and component; a missing path is a per-target error");
  CustomSource=cs; cs.Changed+=Patcher<Action>(pm,"Changed");
  r=Handlers(p,output,"custom-event",T("kind","static","type","Test","path","CustomSource","member","Changed"),T("kind","static","type","Test","path","CustomSource","member","Changed","field","backing"));
  Assert(((string)r["targets"][0]["error"]).Contains("custom add/remove") && (int)r["targets"][1]["sources"][0]["patcherHandlerCount"]==1 && (string)r["targets"][1]["sources"][0]["field"]=="CustomEventSource.backing","a custom add/remove event without field is a clear error; with field it is read",(string)r["targets"][0]["error"]);

  // Request validation: the whole request is rejected.
  string Rejected(JArray targets,string issued=null) { var id=HandlersRequest(output,"bad",targets,null,issued); Poll(p); var x=HandlersResult(output,id); return x!=null && (string)x["status"]=="rejected" ? (string)x["error"] : "not rejected: " + x; }
  var good=T("kind","static","type","Map.Runtime.MapManager","path","_instance","member","OnTileBuilt");
  Assert(Rejected(new JArray(T("kind","weird","type","X"))).Contains("kind must be static, objects, scene or eventBus"),"unknown target kind rejected");
  Assert(Rejected(new JArray(T("kind","eventBus","type","X","member","Y"))).Contains("'member' is not allowed for a eventBus target"),"field not allowed for the kind rejected");
  Assert(Rejected(new JArray(T("kind","objects","member","X"))).Contains("needs 'type'"),"missing required field rejected");
  Assert(Rejected(new JArray(T("kind","static","type","X","path","A..B","member","M"))).Contains("member names separated by '.'"),"empty chain step rejected");
  Assert(Rejected(new JArray()).Contains("1 to 32"),"empty target list rejected");
  Assert(Rejected(new JArray(good),DateTime.UtcNow.AddSeconds(-30).ToString("o",System.Globalization.CultureInfo.InvariantCulture)).Contains("invalid or stale"),"stale handlers request rejected");
  var rid=HandlersRequest(output,"replay",new JArray(good)); Poll(p); var first=File.ReadAllText(Path.Combine(output,"Handlers-"+rid+".result.json"));
  HandlersRequest(output,"replay",new JArray(good),rid); Poll(p);
  Assert(File.ReadAllText(Path.Combine(output,"Handlers-"+rid+".result.json"))==first && !File.Exists(Path.Combine(output,"Handlers-"+rid+".request.json")),"replayed handlers id keeps the first result");
  var extra=Guid.NewGuid().ToString("N"); File.WriteAllText(Path.Combine(output,"Handlers-"+extra+".request.json"),new JObject{["schemaVersion"]=1,["id"]=extra,["issuedUtc"]=Now(),["phase"]="x",["targets"]=new JArray(good),["more"]=1}.ToString()); Poll(p);
  Assert(((string)HandlersResult(output,extra)["error"]).Contains("fields must be exactly"),"extra request field rejected");
  Map.Runtime.MapManager.Use(null); Game.Diagnostics.MessageCollector.Shared=null; Game.MapEditor.MapEditorController.Shared=null; EventBetter.Clear();
 }
 internal static CustomEventSource CustomSource; internal static Core.UndoManager UndoTarget;
 // A closure of its own, so its display class holds exactly the one wrapped delegate.
 static Action Wrap(Action a)=>()=>a();
 // --serve-handlers <outputDir> <seconds>: a loaded probe answering Handlers requests in a synthetic world shaped like a
 // game session after reload 1 with the editor panel open (for Request-Handlers.ps1 tests).
 static int ServeHandlers(string output,double seconds) {
  PerformanceObserver.IdentityAssemblies=new string[0]; PerformanceObserver.ProductAssemblies=new string[0];
  var mod=Path.Combine(Path.GetTempPath(),"probe-serve-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(mod);
  try {
   File.WriteAllText(Path.Combine(mod,"PerformanceProbe.config.json"),new JObject{["outputDirectory"]=output,["sourceCommit"]=new string('a',40)}.ToString());
   var p=new PerformanceObserver(); p.Init(mod); p.Loaded();
   var pm=PatcherMethods(); var scene=new UnityEngine.SceneManagement.Scene{name="Serve"};
   UnityEngine.GameObject Go(string n)=>new UnityEngine.GameObject(n){scene=scene};
   var oldMm=Go("Map Manager").AddComponent<Map.Runtime.MapManager>(); var mm=Go("Map Manager").AddComponent<Map.Runtime.MapManager>(); Map.Runtime.MapManager.Use(mm);
   Add(oldMm,"OnTileBuilt",new Action<int>(x=>{})); Add(mm,"OnTileBuilt",new Action<int>(x=>{})); Add(mm,"OnTileBuilt",Patcher<Action<int>>(pm,"TileBuilt"));
   var mc=new Game.Diagnostics.MessageCollector(); Game.Diagnostics.MessageCollector.Shared=mc; Add(mc,"OnMessageAdded",new Action<string>(x=>{}));
   var ec=Go("Map Editor").AddComponent<Game.MapEditor.MapEditorController>(); Game.MapEditor.MapEditorController.Shared=ec; Add(ec.MapEditor.UndoManager,"DidChange",Patcher<Action>(pm,"Changed"));
   var panel=Go("RailroaderScenePatcher.UI.Window.ScenePatchWindow"); var win=panel.AddComponent<UI.Windows.Window>(); panel.AddComponent<RailroaderScenePatcher.UI.Window.ScenePatchWindow>();
   Add(win,"OnShownDidChange",Patcher<Action<bool>>(pm,"Shown")); Add(win,"OnDidResize",Patcher<Action<UnityEngine.Vector2>>(pm,"Resized"));
   var gizmo=Go("Gizmo").AddComponent<RailroaderScenePatcher.World.GizmoController>(); EventBetter.Clear();
   EventBetter.Add(typeof(Game.Events.WorldDidMoveEvent),gizmo,Patcher<Action<Game.Events.WorldDidMoveEvent>>(pm,"WorldMoved"));
   EventBetter.Add(typeof(Game.Events.WorldDidMoveEvent),Go("Avatar").AddComponent<UnityEngine.MonoBehaviour>(),new Action<Game.Events.WorldDidMoveEvent>(e=>{}));
   var until=DateTime.UtcNow.AddSeconds(seconds);
   while(DateTime.UtcNow<until) {
    if(File.Exists(Path.Combine(output,"serve-no-editor"))) { Game.MapEditor.MapEditorController.Shared=null; }
    Poll(p); System.Threading.Thread.Sleep(20);
   }
   return 0;
  } finally { Directory.Delete(mod,true); }
 }
 static void UiStyleTests(PerformanceObserver p,string output,string commit) {
  System.Threading.Thread.Sleep(30);
  // Native layout as the observer saw it: overlay canvas under the window manager, editor window, rows, segments, labels.
  var wm=new UnityEngine.GameObject("WindowManager");
  var modals=Ui(wm,"Canvas - Modals",0,0,2560,1440); var modalCanvas=modals.AddComponent<UnityEngine.Canvas>(); modalCanvas.scaleFactor=1.25f; modalCanvas.sortingOrder=3;
  const string E="WindowManager/Canvas - Modals/Game.MapEditor.MapEditorWindow";
  var editor=Ui(modals,"Game.MapEditor.MapEditorWindow",12,786,580,620);
  var content=Ui(editor,"Content",12,786,580,620); var vlg=content.AddComponent<UnityEngine.UI.VerticalLayoutGroup>(); vlg.padding=new UnityEngine.UI.RectOffset(1,2,3,4);
  var row=Ui(content,"Row",12,1370,580,30); row.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>().spacing=4;
  var select=Ui(row,"Select",12,1370,80,30); var img=select.AddComponent<UnityEngine.UI.Image>(); img.Use(new UnityEngine.Sprite{name="ButtonBackgroundNew"}); img.type=UnityEngine.UI.Image.Type.Sliced; select.AddComponent<UnityEngine.CanvasRenderer>();
  var btn=select.AddComponent<UnityEngine.UI.Button>(); btn.transition=UnityEngine.UI.Selectable.Transition.ColorTint; btn.targetGraphic=img; btn.state=1;
  btn.colors=new UnityEngine.UI.ColorBlock{normalColor=C(1,1,1,1),highlightedColor=C(0.9f,0.9f,0.9f,1),pressedColor=C(0.7f,0.7f,0.7f,1),selectedColor=C(0.95f,0.95f,0.95f,1),disabledColor=C(0.78f,0.78f,0.78f,0.5f),colorMultiplier=1};
  Label(select,"Select","Montserrat-Medium SDF",16,C(0.745098054f,0.709803939f,0.6392157f,1));
  var save=Ui(row,"Save",96,1370,80,30); var sbtn=save.AddComponent<UnityEngine.UI.Button>(); sbtn.Allow(false); sbtn.state=4;
  Label(save,"Save","Montserrat-Medium SDF",16,C(0.745098054f,0.709803939f,0.6392157f,0.5f),0.5f);
  var tab=Ui(content,"Tab",12,1330,100,30); var toggle=tab.AddComponent<UnityEngine.UI.Toggle>(); toggle.Set(true); toggle.groupsAllow=false;
  var grid=Ui(content,"Grid",12,1000,240,300); var glg=grid.AddComponent<UnityEngine.UI.GridLayoutGroup>(); glg.spacing=new UnityEngine.Vector2(4,6); glg.cellSize=new UnityEngine.Vector2(32,32); glg.constraint=UnityEngine.UI.GridLayoutGroup.Constraint.FixedColumnCount;
  var le=grid.AddComponent<UnityEngine.UI.LayoutElement>(); le.minWidth=240; le.preferredWidth=240; le.flexibleHeight=10000;
  var legacy=Ui(content,"Legacy",12,960,580,20); var text=legacy.AddComponent<UnityEngine.UI.Text>(); text.text=new string('x',100)+"\n"; text.font=new UnityEngine.Font{name="Arial"}; text.fontSize=14; text.alignment=UnityEngine.TextAnchor.MiddleLeft; text.fontStyle=UnityEngine.FontStyle.Bold;
  var hidden=Ui(content,"Hidden",12,900,10,10); Ui(hidden,"Inside",12,900,10,10); hidden.SetActive(false);
  var popup=Ui(editor,"Popup",300,900,200,100); popup.AddComponent<UnityEngine.Canvas>().sortingOrder=5; Label(popup,"<style=H3>Track</style>","Montserrat-Medium SDF",22,C(0.8156863f,0.7950737f,0.746353f,1));
  Ui(modals,"Game.MapEditor.MapEditorWindowX",0,0,10,10);
  var patcher=Ui(modals,"RailroaderScenePatcher.ScenePatchWindow",1788,768,760,660); Ui(patcher,"Body",1788,768,760,620).AddComponent<UnityEngine.UI.HorizontalLayoutGroup>().spacing=8;
  var global=Ui(null,"Global UI",0,0,2560,1440); var gc=global.AddComponent<UnityEngine.Canvas>(); gc.renderMode=UnityEngine.RenderMode.ScreenSpaceCamera;
  var cam=new UnityEngine.GameObject("UI Camera").AddComponent<UnityEngine.Camera>(); cam.offset=new UnityEngine.Vector2(10,20); gc.worldCamera=cam;
  Ui(global,"ModalAlert(Clone)",1080,620.675f,400,198.65f);
  var labels=Ui(null,"World Labels",0,0,5,5); labels.AddComponent<UnityEngine.Canvas>().renderMode=UnityEngine.RenderMode.WorldSpace; Ui(labels,"Tag",0,0,1,1);
  Ui(null,"Off Canvas",0,0,5,5).AddComponent<UnityEngine.Canvas>().enabled=false;
  int gw=UnityEngine.UI.Graphic.Writes, sw=UnityEngine.UI.Selectable.Writes, crr=UnityEngine.UI.Graphic.CanvasRendererReads;
  UnityEngine.Screen.width=2560; UnityEngine.Screen.height=1440;

  var r=Capture(p,output,"native-editor",E);
  var keys=new[]{"schemaVersion","status","request","root","utc","frame","processId","observerEpoch","observerLoadId","screen","rootCanvases","nodeCount","inactiveSkipped","truncated","nodes","identity","errors"};
  Assert(r!=null && (string)r["status"]=="complete" && r.Properties().Select(x=>x.Name).SequenceEqual(keys),"ui style capture completes with the documented fields ("+(string)r?["status"]+" "+r?["errors"]+")");
  var paths=r["nodes"].Select(n=>((string)n["path"]).StartsWith(E)?((string)n["path"]).Substring(E.Length):(string)n["path"]).ToArray();
  Assert(string.Join(",",paths)==",/Content,/Content/Row,/Content/Row/Select,/Content/Row/Select/Label,/Content/Row/Save,/Content/Row/Save/Label,/Content/Tab,/Content/Grid,/Content/Legacy,/Popup,/Popup/Label" && (int)r["nodeCount"]==12 && (int)r["inactiveSkipped"]==1,"root prefix selects the window subtree only, in hierarchy order, skipping the inactive subtree and the window with a longer name ("+string.Join(",",paths)+")");
  var canv=r["rootCanvases"];
  Assert(string.Join(",",canv.Select(c=>(string)c["path"]))=="Global UI,WindowManager/Canvas - Modals,World Labels" && (float)canv[1]["scaleFactor"]==1.25f && (string)canv[1]["renderMode"]=="ScreenSpaceOverlay" && (int)canv[1]["sortingOrder"]==3 && (string)canv[0]["worldCamera"]=="UI Camera" && string.Join(",",canv[1]["children"].Select(c=>(string)c["name"]))=="Game.MapEditor.MapEditorWindow,Game.MapEditor.MapEditorWindowX,RailroaderScenePatcher.ScenePatchWindow","active root canvases listed with scale factor, render mode and first-level children; disabled canvas left out");
  Assert((int)r["screen"]["width"]==2560 && (int)r["screen"]["height"]==1440 && (string)r["identity"]["sourceCommit"]==commit && (string)r["request"]["phase"]=="native-editor","screen size, identity and phase recorded");
  JToken N(JObject x,string suffix)=>x["nodes"].First(n=>(string)n["path"]==E+suffix);
  var s=N(r,"/Content/Row/Select"); var sg=s["graphics"][0]; var ss=s["selectables"][0];
  Assert(Nums(s["screenRect"],12,1370,92,1400) && Nums(s["size"],80,30) && (string)s["canvas"]=="WindowManager/Canvas - Modals","screen bounds in bottom-left pixels, size in canvas units, owning canvas");
  Assert((string)sg["component"]=="UnityEngine.UI.Image" && (string)sg["sprite"]=="ButtonBackgroundNew" && (string)sg["imageType"]=="Sliced" && Nums(sg["color"],1,1,1,1) && (float)sg["inheritedAlpha"]==1,"image sprite, type and tint");
  Assert((string)ss["component"]=="UnityEngine.UI.Button" && (bool)ss["interactable"] && (bool)ss["isInteractable"] && (string)ss["transition"]=="ColorTint" && (string)ss["selectionState"]=="Highlighted" && (string)ss["targetGraphic"]==E+"/Content/Row/Select" && Nums(ss["colors"]["disabled"],0.78f,0.78f,0.78f,0.5f) && (float)ss["colors"]["colorMultiplier"]==1,"selectable interactable state, transition, colors and current selection state");
  var l=N(r,"/Content/Row/Select/Label")["graphics"][0];
  Assert((string)l["component"]=="TMPro.TextMeshProUGUI" && (string)l["text"]=="Select" && (string)l["font"]=="Montserrat-Medium SDF" && (float)l["fontSize"]==16 && Nums(l["color"],0.745098054f,0.709803939f,0.6392157f,1) && (string)l["alignment"]=="Center" && (string)l["fontStyle"]=="Normal" && (bool)l["richText"] && !(bool)l["autoSize"],"text font asset, size, RGBA and alignment");
  var sv=N(r,"/Content/Row/Save")["selectables"][0]; var svl=N(r,"/Content/Row/Save/Label")["graphics"][0];
  Assert(!(bool)sv["interactable"] && !(bool)sv["isInteractable"] && (string)sv["selectionState"]=="Disabled" && (string)sv["transition"]=="None" && sv["colors"]==null && (float)svl["color"][3]==0.5f && (float)svl["inheritedAlpha"]==0.5f,"disabled control: state, alpha and inherited alpha");
  var tg=N(r,"/Content/Tab")["selectables"][0];
  Assert((bool)tg["isOn"] && (bool)tg["interactable"] && !(bool)tg["isInteractable"],"toggle isOn; interactable flag and IsInteractable() reported separately");
  var c=N(r,"/Content")["layoutGroups"][0]; var rw=N(r,"/Content/Row")["layoutGroups"][0];
  Assert((string)c["component"]=="UnityEngine.UI.VerticalLayoutGroup" && (float)c["spacing"]==0 && Nums(c["padding"],1,2,3,4) && (string)c["childAlignment"]=="UpperLeft" && (float)rw["spacing"]==4,"layout group spacing and padding");
  var gr=N(r,"/Content/Grid"); var gl=gr["layoutGroups"][0]; var ge=gr["layoutElements"][0];
  Assert(Nums(gl["spacing"],4,6) && Nums(gl["cellSize"],32,32) && (string)gl["constraint"]=="FixedColumnCount" && Nums(ge["min"],240,-1) && Nums(ge["preferred"],240,-1) && Nums(ge["flexible"],-1,10000),"grid spacing and layout element sizes");
  var lg=N(r,"/Content/Legacy")["graphics"][0];
  Assert((string)lg["component"]=="UnityEngine.UI.Text" && (string)lg["text"]==new string('x',80) && (int)lg["textLength"]==101 && (string)lg["font"]=="Arial" && (int)lg["fontSize"]==14 && (string)lg["alignment"]=="MiddleLeft" && (string)lg["fontStyle"]=="Bold" && lg["inheritedAlpha"].Type==JTokenType.Null,"legacy Text captured; text truncated to 80 characters with its length");
  var pl=N(r,"/Popup/Label");
  Assert((string)pl["canvas"]==E+"/Popup" && (string)pl["graphics"][0]["text"]=="<style=H3>Track</style>" && (float)pl["graphics"][0]["fontSize"]==22,"nested canvas named as owner; rich-text style tags kept in the text");
  Assert(UnityEngine.UI.Graphic.Writes==gw && UnityEngine.UI.Selectable.Writes==sw && UnityEngine.UI.Graphic.CanvasRendererReads==crr && toggle.isOn && !hidden.activeSelf && img.sprite.name=="ButtonBackgroundNew","capture never writes UI properties and never touches Graphic.canvasRenderer");

  var a=Capture(p,output,"native-alert","Global UI/ModalAlert(Clone)");
  Assert((string)a["status"]=="complete" && (int)a["nodeCount"]==1 && Nums(a["nodes"][0]["screenRect"],1090,640.675f,1490,839.325f) && (string)a["nodes"][0]["canvas"]=="Global UI","screen-space camera canvas converts through its camera");
  var pw=Capture(p,output,"patcher","WindowManager/Canvas - Modals/RailroaderScenePatcher.ScenePatchWindow");
  Assert((string)pw["status"]=="complete" && (int)pw["nodeCount"]==2 && (float)pw["nodes"][1]["layoutGroups"][0]["spacing"]==8,"a second capture targets the patcher window");
  var w=Capture(p,output,"world","World Labels");
  Assert((string)w["status"]=="complete" && (int)w["nodeCount"]==2 && w["nodes"].All(n=>n["screenRect"].Type==JTokenType.Null),"world-space canvas without camera: no screen bounds");
  var none=Capture(p,output,"none","WindowManager/Canvas - Modals/Nope");
  Assert((string)none["status"]=="incomplete" && (int)none["nodeCount"]==0 && none["errors"].Any(e=>((string)e).Contains("matches no active RectTransform")) && none["rootCanvases"].Count()==3,"a prefix without matches is incomplete and still lists the canvases on offer");
  var hid=Capture(p,output,"hidden",E+"/Content/Hidden");
  Assert((string)hid["status"]=="incomplete" && (int)hid["inactiveSkipped"]==1 && (int)hid["nodeCount"]==0,"an inactive target is counted, not captured");
  img.broken=true; var broken=Capture(p,output,"broken",E+"/Content/Row/Select"); img.broken=false;
  var bn=broken["nodes"][0];
  Assert((string)broken["status"]=="incomplete" && ((string)bn["graphics"][0]["error"]).Contains("sprite unreadable") && bn["selectables"].Count()==1 && broken["errors"].Any(e=>((string)e).Contains(E+"/Content/Row/Select")),"a failing getter is recorded per component; the rest of the node is still captured");

  // Rejections.
  UnityEngine.Debug.Lines.Clear(); var bad=Capture(p,output,"reject","WindowManager//Canvas - Modals");
  Assert((string)bad["status"]=="rejected" && ((string)bad["error"]).Contains("non-empty names") && UnityEngine.Debug.Lines.Any(x=>x.StartsWith("ERR [GameTest PerformanceProbe] ui style request")),"ui style rejects an empty path segment, loudly");
  Assert((string)Capture(p,output,"Bad Phase",E)["status"]=="rejected","ui style rejects an invalid phase");
  string id=Guid.NewGuid().ToString("N"); UiWrite(output,id,new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=Now(),["phase"]="x",["root"]=E,["write"]=true}); Poll(p);
  Assert(((string)UiResult(output,id)["error"]).Contains("fields"),"ui style rejects unknown request fields");
  id=Guid.NewGuid().ToString("N"); UiWrite(output,id,new JObject{["schemaVersion"]=1,["id"]=id,["issuedUtc"]=DateTime.UtcNow.AddSeconds(-30).ToString("o"),["phase"]="x",["root"]=E}); Poll(p);
  Assert((string)UiResult(output,id)["status"]=="rejected","ui style rejects a stale request");
  string first=(string)r["request"]["id"]; var original=File.ReadAllText(Path.Combine(output,"UiStyle-"+first+".result.json"));
  UnityEngine.Debug.Lines.Clear(); UiRequest(output,"replay",E,first); Poll(p);
  Assert(File.ReadAllText(Path.Combine(output,"UiStyle-"+first+".result.json"))==original && !File.Exists(Path.Combine(output,"UiStyle-"+first+".request.json")) && UnityEngine.Debug.Lines.Any(x=>x.Contains("replayed")),"a replayed id is refused and leaves the earlier result intact");
  p.Unloaded(); id=UiRequest(output,"unloaded",E); Poll(p);
  Assert((string)UiResult(output,id)["status"]=="rejected" && ((string)UiResult(output,id)["error"]).Contains("no world loaded"),"ui style requires a loaded world");
  p.Loaded(); System.Threading.Thread.Sleep(30);
 }
 // Reports whether the 14 patch targets exist in a real product build (informational).
 static int ProductTargets(string build,string gameManaged) {
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{ string n=new AssemblyName(e.Name).Name+".dll"; foreach(var dir in new[]{build,gameManaged}) { var c=Path.Combine(dir,n); if(File.Exists(c)) return Assembly.LoadFrom(c); } return null; };
  var asms=new[]{Assembly.LoadFrom(Path.Combine(build,"RailroaderScenePatcher.dll")),Assembly.LoadFrom(Path.Combine(build,"RailroaderScenePatcher.Core.dll"))};
  int missing=0;
  foreach(var t in PerformanceObserver.Targets) {
   var type=asms.Select(a=>a.GetType(t[0],false)).FirstOrDefault(x=>x!=null);
   int n=type==null?0:type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static).Count(m=>m.Name==t[1] && m.GetParameters().Length==int.Parse(t[2]));
   bool optional=t.Length>4 && t[4]=="optional";
   Console.WriteLine((n==1?"present ":optional?"missing (optional, skipped) ":"MISSING ")+t[0]+"."+t[1]+"/"+t[2]); if(n!=1 && !optional) missing++;
  }
  Console.WriteLine(missing==0?"ALL REQUIRED TARGETS PRESENT":missing+" REQUIRED TARGETS MISSING: the probe would disable itself on this build");
  return 0;
 }
}
