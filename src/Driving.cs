using Colossal.Mathematics;
using Game.Net;
using Control=CityDirections.DriveTiming.Control;

namespace CityDirections
{
    internal sealed partial class Itinerary
    {
        DriveTiming driving;
        internal float ClearDriveSeconds;
        bool lastStop;

        // Use the clipped route geometry. A pin halfway down the street
        // should not charge for the portion behind the car.
        void AddDriveSection(Network network,Link link,SegmentInfo part,CarLane lane)
        {
            driving??=new DriveTiming();
            var flags=lane.m_Flags;
            var control=Control.None;
            bool signal=(flags&CarLaneFlags.TrafficLights)!=0;
            bool stop=!signal&&(flags&CarLaneFlags.Stop)!=0;
            if(stop&&!lastStop)control|=Control.Stop;
            lastStop=stop;
            if(!signal&&!part.Ramp&&(flags&CarLaneFlags.Yield)!=0)control|=Control.Yield;
            if(part.Roundabout)control|=Control.Circle;
            if(part.Turn==2)control|=Control.UTurn;
            else if(part.Turn!=0&&!part.Ramp)control|=Control.Turn;
            if(signal&&!part.Ramp)control|=Control.Signal;
            if(link.Road==Unity.Entities.Entity.Null&&(control&(Control.UTurn|Control.Turn|Control.Circle))!=0)
                control|=Control.JunctionTurn;
            var mid=MathUtils.Tangent(link.Curve,.5f).xz;
            double bend=DriveTiming.Bend(part.EnterX,part.EnterZ,mid.x,mid.y,part.LeaveX,part.LeaveZ);
            driving.Add(link.Length,lane.m_SpeedLimit,network.DriveLoss(link.Entity,link.Road,link.EdgeSpan,lane),bend,control);
        }

        // Read the current flow when a comparison is requested, even if the
        // previous suggestions have been on screen for several minutes.
        internal bool DrivingTimes(Network network,out float clear,out float usual)
        {
            clear=usual=0;
            if(driving==null||driving.Count!=Links.Count)return false;
            for(int i=0;i<Links.Count;i++){
                var part=Links[i];
                if(!network.Valid(part.Entity))return false;
                if(!part.Motor)continue;
                if(!network.EM.HasComponent<CarLane>(part.Entity))return false;
                var lane=network.EM.GetComponentData<CarLane>(part.Entity);
                driving.Update(i,lane.m_SpeedLimit,network.DriveLoss(part.Entity,part.Road,part.EdgeSpan,lane));
            }
            if(!driving.Measure(out clear,out usual))return false;
            ClearDriveSeconds=clear;
            Seconds=usual;
            SimulationSeconds=driving.Simulation(clear,usual);
            return true;
        }
    }
}
