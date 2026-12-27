using System;
using Unity.Mathematics;
using Game.Pathfind;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        // Only the detached TripQuery issues jobs here. The normal planner,
        // its automatic tab comparisons and the walking scan take precedence.
        void UpdateComparisons()
        {
            if(boardSearch==null||!ComparisonsBusy)return;
            try{
                if(boardCurrent==null&&boardSearch.Busy&&boardSearch.WalkReady)boardSearch.Reset();
                if(!open)return;
                var request=pendingBoard;
                if(request!=null){
                    if((request.verb=="open"||request.verb=="use")&&(search.Busy||pendingSlot>=0||commands.Count>0))return;
                    pendingBoard=null;
                    BoardAction(request);
                    if(request.verb!="close")PublishBoard();
                    return;
                }
                if(boardCurrent==null&&boardWork.Count==0)return;
                if(boardCurrent==null&&boardSearch.Busy)return;
                if(WalkingBusy||EditorBusy||search.Busy||comparing||commands.Count>0||pendingSlot>=0||
                   Game.SceneFlow.GameManager.instance.gameMode!=Game.GameMode.Game)return;
                if(!boardSearch.WalkReady||!boardSearch.WalkGraph(out var graph))return;
                var job=boardCurrent??=boardWork.Dequeue();
                if(job.Revision!=mapVersion||job.RoadCount!=network.WalkRoadCount||
                   (job.Explain!=null&&job.Explain!=Active)){
                    CancelBoard();boardMessage="The map or trip changed. Check again.";PublishBoard();return;
                }
                if(!StepBoard(job,graph))return;
                boardCurrent=null;boardSearch.Reset();PublishBoard();
            }catch(Exception ex){
                Mod.Log.Warn("Saved trip check unavailable: "+ex.Message);
                CancelBoard();boardWhy=null;boardMessage="Could not finish the check. Refresh the trip and try again.";
                PublishBoard();
            }
        }
        bool ReportBoardFailure(TripWork job,string reason)
        {
            if(job.Explain!=null)boardMessage=reason;
            else{job.Mark.Checked=true;job.Mark.Reason=reason;job.Mark.After=null;}
            return true;
        }
        bool PricePair(TripWork job,Itinerary other,string otherKind,NativePathfindData graph)
        {
            var mark=job.Mark;
            uint frame=simulation.frameIndex;
            if(mark.Mode==RouteLogic.Transit)network.Transit.Refresh(true);
            // Create independent copies in one update so a change of path
            // cannot be mixed with a wait or a change of clock.
            var first=ComparisonSample.Reprice(network,job.Explain,mark.Mode,graph,frame);
            if(first==null)return ReportBoardFailure(job,"The selected path changed or lost service. Recalculate the trip.");
            var second=ComparisonSample.Reprice(network,other,mark.Mode,graph,frame);
            if(!mark.Theory){displayedPrice=first;displayedPath=job.Explain;}
            boardWhy=new {
                selected=first,other=second,same=first.Same(second),otherKind,
                before=first.Curves,after=second?.Curves,mode=mark.Mode,theoretical=mark.Theory,
                filtered=mark.Preferences?.Active??false,original=job.Explain.Seconds
            };
            return true;
        }

        bool StepBoard(TripWork job,NativePathfindData graph)
        {
            var m=job.Mark;
            if(!job.Started){
                job.Started=true;
                if(!m.A.Check(network,m.Mode,graph)||!m.B.Check(network,m.Mode,graph))
                    return ReportBoardFailure(job,"A saved endpoint changed or lost access.");
                if(job.Explain!=null){
                    if(m.Theory)return PricePair(job,job.Alternative,"usual",graph);
                    if((m.Preferences?.Active??false)||m.Mode==RouteLogic.Walk||m.Mode==RouteLogic.Cycle)
                        return PricePair(job,job.Alternative,"alternate",graph);
                }
                boardSearch.StartSearch(m.A.Point,m.B.Point,m.Mode,false,m.Preferences);
                if(boardSearch.Busy)return false;
            }
            if(boardSearch.Busy){
                boardSearch.Poll();
                if(boardSearch.Busy)return false;
            }
            if(!m.A.Matches(boardSearch.Start)||!m.B.Matches(boardSearch.End))
                return ReportBoardFailure(job,"The endpoint or platform no longer matches.");
            if(!job.Expanded&&m.Wider&&boardSearch.CanExpand){
                job.Expanded=true;boardSearch.SetExpanded(true,null);
                if(boardSearch.Busy)return false;
            }
            if(!job.Ideal&&(job.Explain!=null||m.Theory)&&boardSearch.CanCompare){
                job.Ideal=true;boardSearch.BeginTheory(0);
                if(boardSearch.Busy)return false;
            }
            if(job.Explain!=null)return PricePair(job,boardSearch.Theoretical&&boardSearch.Routes.Count>0?
                boardSearch.Routes[0]:null,"clear",graph);
            if(m.Theory&&!boardSearch.Theoretical)
                return ReportBoardFailure(job,"No clear alternative could be verified.");
            Itinerary best=null;
            bool preferDirect=m.Preferences?.preferDirect??false;
            foreach(var option in boardSearch.Routes){
                if(!ComparisonSample.Usable(option))continue;
                if(best!=null){
                    bool fromDirect=preferDirect&&best.Journey?.transfers==0;
                    bool toDirect=preferDirect&&option.Journey?.transfers==0;
                    if(fromDirect!=toDirect?fromDirect:best.Seconds<=option.Seconds)continue;
                }
                best=option;
            }
            var result=ComparisonSample.Capture(network,best,m.Mode,simulation.frameIndex,m.Theory);
            if(result==null)return ReportBoardFailure(job,string.IsNullOrEmpty(boardSearch.Notice)?
                "No matching journey was verified.":boardSearch.Notice);
            m.Reason="";
            if(m.Before==null){
                m.Before=result;m.Checked=false;
            }else{
                m.OldMissing=m.Before.Missing(network);
                m.After=result;m.Checked=true;
            }
            return true;
        }
    }
}
