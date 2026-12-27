using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.Pathfind;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        sealed class BoardCommand
        {
            public int sequence {get;set;}
            public int id {get;set;}
            public int slot {get;set;}
            public int mapVersion {get;set;}
            public int choice {get;set;}=-1;
            public string verb {get;set;}
            public string name {get;set;}
            public bool reverse {get;set;}
            public bool fromWhy {get;set;}
        }
        sealed class PlaceMark
        {
            internal int Id;
            internal string Name;
            internal SavedAccess Point;
        }
        sealed class TripMark
        {
            internal int Id,Mode;
            internal bool Wider,Theory,Checked,OldMissing;
            internal string Name,Reason="";
            internal SavedAccess A,B;
            internal TransitPreferences Preferences;
            internal ComparisonSample Before,After;
            internal object Row()=>new {
                id=Id,name=Name,start=A.Point.Name,end=B.Point.Name,mode=Mode,wider=Wider,theoretical=Theory,
                preferences=Preferences,before=Before,after=After,reason=Reason,checkedNow=Checked,
                missing=OldMissing,same=Before?.Same(After)??false
            };
        }
        sealed class TripWork
        {
            internal TripMark Mark;
            internal int Revision,RoadCount;
            internal bool Started,Expanded,Ideal;
            internal Itinerary Explain,Alternative;
        }
        sealed class BaselineEdit
        {
            internal TripMark Mark;
            internal ComparisonSample Previous;
            internal bool Missing;
        }

        const int TripLimit=10,PlaceLimit=20;
        ValueBinding<string> comparisons;
        TripQuery boardSearch;
        readonly List<PlaceMark> bookmarks=new List<PlaceMark>();
        readonly List<TripMark> benchmarks=new List<TripMark>();
        readonly Queue<TripWork> boardWork=new Queue<TripWork>();
        TripWork boardCurrent;
        BoardCommand pendingBoard;
        int boardSequence,boardSerial,boardFocus,boardCount;
        object boardWhy;
        ComparisonSample displayedPrice;
        Itinerary displayedPath;
        BaselineEdit boardUndo;
        string boardMessage="";
        bool boardApplied;
        bool ComparisonsBusy=>pendingBoard!=null||boardCurrent!=null||boardWork.Count>0||boardSearch?.Busy==true;

        void CreateComparisons()
        {
            boardSearch=new TripQuery(World,network);
            AddBinding(comparisons=new ValueBinding<string>(Group,"comparisons","{}"));
            AddBinding(new TriggerBinding<string>(Group,"tripRequest",ReceiveTripRequest));
        }
        void ReceiveTripRequest(string json)
        {
            if(!open||string.IsNullOrEmpty(json)||json.Length>1024)return;
            try{
                var q=JsonConvert.DeserializeObject<BoardCommand>(json);
                if(q==null||q.sequence<=0||string.IsNullOrEmpty(q.verb))return;
                // A panel being replaced can post its cleanup after its successor.
                if(q.verb=="close"&&q.sequence!=(pendingBoard?.sequence??boardSequence))return;
                pendingBoard=q;
            }catch(JsonException){}
        }
        void CancelBoard()
        {
            boardCurrent=null;boardWork.Clear();boardCount=0;
            // Retire the jobs before reclaiming their buffers. Poll would
            // schedule another batch of alternatives from an abandoned query.
            if(boardSearch!=null&&boardSearch.WalkReady)boardSearch.Reset();
        }
        void ClearComparisons(bool unload)
        {
            CancelBoard();
            pendingBoard=null;boardWhy=null;
            displayedPrice=null;displayedPath=null;
            boardSequence=boardFocus=0;
            boardApplied=false;boardMessage="";
            if(unload){
                boardSearch?.Reset();
                benchmarks.Clear();bookmarks.Clear();boardUndo=null;
            }
            comparisons?.Update("{}");
        }
        void DisposeComparisons(){ClearComparisons(true);boardSearch?.Dispose();}
        void PublishBoard()
        {
            var selected=benchmarks.Find(x=>x.Id==boardFocus);
            comparisons.Update(JsonConvert.SerializeObject(new {
                sequence=boardSequence,why=boardWhy,notice=boardMessage,applied=boardApplied,
                busy=boardCurrent!=null||boardWork.Count>0,total=boardCount,
                done=boardCount-boardWork.Count-(boardCurrent!=null?1:0),
                undo=boardUndo?.Mark.Id??0,focus=boardFocus,
                paths=selected==null?null:new {before=selected.Before?.Curves,after=selected.After?.Curves},
                trips=benchmarks.ConvertAll(t=>t.Row()),places=bookmarks.ConvertAll(p=>new {
                    id=p.Id,name=p.Name,kind=p.Point.Kind,label=p.Point.Point.Name,
                    valid=p.Point.Valid(network),platform=p.Point.Point.ExactStop
                })
            }));
        }
        static string BoardName(string raw,string fallback)
        {
            string title=string.IsNullOrWhiteSpace(raw)?fallback:raw.Trim();
            return title.Length>90?title.Substring(0,90):title;
        }
        void QueueBoard(TripMark trip,Itinerary why=null,Itinerary alternate=null)
        {
            boardCount++;
            boardWork.Enqueue(new TripWork{Mark=trip,Explain=why,Alternative=alternate,
                Revision=mapVersion,RoadCount=network.WalkRoadCount});
        }
        TripMark CurrentMark(string name)
        {
            if(search.Busy||!ComparisonSample.Usable(Active)||search.Start==null||search.End==null||
               mode<0||mode>RouteLogic.Cycle||ViewingLine)return null;
            return new TripMark{
                A=new SavedAccess(network,search.Start),B=new SavedAccess(network,search.End),
                Name=BoardName(name,search.Start.Name+" → "+search.End.Name),
                Mode=mode,Wider=search.MoreSearched,Theory=search.Theoretical,
                Preferences=mode==RouteLogic.Transit?transitPreferences?.Copy():null
            };
        }
        void SaveBenchmark(BoardCommand q)
        {
            if(benchmarks.Count+(q.reverse?2:1)>TripLimit){boardMessage="Keep up to ten trips. Remove a saved trip first.";return;}
            var mark=CurrentMark(q.name);
            if(mark==null){boardMessage="Choose a complete trip first.";return;}
            if(q.fromWhy&&!mark.Theory){
                if(displayedPrice==null||displayedPath!=Active||
                   displayedPrice.Identity!=Active.ComparisonIdentity(network)){
                    boardMessage="Selection changed. Check the route again before saving.";return;
                }
                // Preserve the freshly quoted Why price, even if the route
                // card itself last updated earlier or a departure has changed.
                mark.Before=displayedPrice;
            }else mark.Before=ComparisonSample.Capture(network,Active,mode,simulation.frameIndex,mark.Theory);
            if(mark.Before==null){boardMessage="Cannot verify the selected trip. Refresh and retry.";return;}
            mark.Id=++boardSerial;
            benchmarks.Add(mark);
            boardFocus=mark.Id;
            boardMessage="Saved for this city session.";
            if(!q.reverse)return;
            // Compute the opposite direction separately, including one-way roads.
            var reverse=new TripMark{Id=++boardSerial,A=mark.B,B=mark.A,Name=mark.Name+GeneratedNames.Text(" · Return"),
                Mode=mark.Mode,Wider=mark.Wider,Theory=mark.Theory,Preferences=mark.Preferences};
            benchmarks.Add(reverse);
            QueueBoard(reverse);
        }
        void ExplainBenchmark()
        {
            var mark=CurrentMark("");
            if(mark==null){boardMessage="Choose a complete trip to compare.";return;}
            // Use the selected result as the fixed path. Look for a second
            // candidate without changing the planner's map, tab or selection.
            var alternate=mark.Theory?search.PriorSelection:null;
            if(alternate==null&&((mark.Preferences?.Active??false)||mark.Mode==RouteLogic.Walk||mark.Mode==RouteLogic.Cycle)){
                foreach(var candidate in search.Routes)
                    if(candidate!=Active&&ComparisonSample.Usable(candidate)&&
                       (alternate==null||candidate.Seconds<alternate.Seconds))alternate=candidate;
            }
            QueueBoard(mark,Active,alternate);
        }
        void ApplySavedTrip(TripMark mark)
        {
            var graph=search.ReadGraph();
            if(!graph.IsCreated||!mark.A.Check(network,mark.Mode,graph)||!mark.B.Check(network,mark.Mode,graph)){
                boardMessage="An endpoint changed or lost access. Choose new pins.";return;
            }
            Pick(-1);
            mode=mark.Mode;
            if(mode==RouteLogic.Transit)SetPreferences(mark.Preferences?.Copy()??new TransitPreferences());
            pins[0]=mark.A.Point;pins[1]=mark.B.Point;
            Recalculate();
            boardApplied=true;
        }
        void PlaceCommand(BoardCommand q)
        {
            if(q.slot!=0&&q.slot!=1)return;
            if(q.verb=="place"){
                var pin=pins[q.slot];
                if(pin==null){boardMessage="Choose a place first.";return;}
                if(bookmarks.Count>=PlaceLimit){boardMessage="Keep up to twenty places. Remove a place first.";return;}
                bookmarks.Add(new PlaceMark{Id=++boardSerial,Name=BoardName(q.name,pin.Name??GeneratedNames.Text("Place")),Point=new SavedAccess(network,pin)});
                boardMessage="Place saved for this city session.";
                return;
            }
            var item=bookmarks.Find(p=>p.Id==q.id);
            if(item==null)return;
            if(q.verb=="removePlace"){bookmarks.Remove(item);return;}
            var anchor=item.Point;
            var targetMode=anchor.Point.ExactStop&&mode!=RouteLogic.Walk?RouteLogic.Transit:mode;
            var graph=search.ReadGraph();
            if(!graph.IsCreated||!anchor.Check(network,targetMode,graph)){
                boardMessage="That place changed or has no access for this mode.";return;
            }
            mode=targetMode;
            SetPin(q.slot,anchor.Point);
            boardApplied=true;
        }
        void BoardAction(BoardCommand q)
        {
            if(q.verb=="close"){ClearComparisons(false);return;}
            CancelBoard();
            boardSequence=q.sequence;boardMessage="";boardApplied=false;
            if(q.verb!="cancel")boardWhy=null;
            if(q.verb!="save"){displayedPrice=null;displayedPath=null;}
            if(q.verb!="focus")boardFocus=0;
            bool current=q.verb=="why"||q.verb=="save"||q.verb=="place";
            if(current&&((q.mapVersion>0&&q.mapVersion!=mapVersion)||(q.choice>=0&&q.choice!=choice))){
                boardMessage="Selection changed. Retry on the current route.";return;
            }
            if(mode==RouteLogic.Observe||ViewingLine||step>=0){boardMessage="Return to the route planner first.";return;}
            var mark=benchmarks.Find(x=>x.Id==q.id);
            switch(q.verb){
                case "list":return;
                case "cancel":boardMessage="Stopped checking trips.";return;
                case "why":ExplainBenchmark();return;
                case "save":SaveBenchmark(q);displayedPrice=null;displayedPath=null;return;
                case "place":case "use":case "removePlace":PlaceCommand(q);return;
                case "check":
                    foreach(var row in benchmarks){
                        if(q.id>0&&q.id!=row.Id)continue;
                        row.Checked=false;row.After=null;row.Reason="";
                        QueueBoard(row);
                    }
                    if(q.id>0)boardFocus=q.id;
                    return;
                case "focus":boardFocus=mark?.Id??0;return;
                case "undo":
                    if(boardUndo==null)return;
                    var edit=boardUndo;boardUndo=null;
                    edit.Mark.Before=edit.Previous;edit.Mark.OldMissing=edit.Missing;
                    boardFocus=edit.Mark.Id;boardMessage="Restored the previous baseline.";return;
            }
            if(mark==null){boardMessage="This trip is no longer saved.";return;}
            if(q.verb=="remove"){
                if(boardUndo?.Mark==mark)boardUndo=null;
                benchmarks.Remove(mark);
            }else if(q.verb=="open")ApplySavedTrip(mark);
            else if(q.verb=="replace"&&mark.After!=null&&mark.Before!=mark.After){
                boardUndo=new BaselineEdit{Mark=mark,Previous=mark.Before,Missing=mark.OldMissing};
                mark.Before=mark.After;mark.OldMissing=false;boardFocus=mark.Id;
                boardMessage="New baseline saved.";
            }
        }
    }
}
