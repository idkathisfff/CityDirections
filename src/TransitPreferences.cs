using System;
using System.Collections.Generic;

namespace CityDirections
{
    // Request values are copied before use. An ordinary query, its expansion
    // and a saved recheck all use the same captured preferences.
    internal sealed class TransitPreferences
    {
        public int maxTransfers=-1,maxWalk=-1,maxLegWalk=-1,excludeLine;
        public string[] allowed=Array.Empty<string>();
        public bool preferDirect;
        internal bool Active=>maxTransfers>=0||maxWalk>=0||maxLegWalk>=0||excludeLine>0||
            allowed.Length>0||preferDirect;

        internal TransitPreferences Copy()
        {
            var kinds=new List<string>();
            foreach(string type in allowed??Array.Empty<string>()){
                if(string.IsNullOrWhiteSpace(type)||type.Length>48||kinds.Contains(type))continue;
                kinds.Add(type);
            }
            return new TransitPreferences{
                maxTransfers=Math.Max(-1,maxTransfers),maxWalk=Math.Max(-1,maxWalk),maxLegWalk=Math.Max(-1,maxLegWalk),
                excludeLine=Math.Max(0,excludeLine),allowed=kinds.ToArray(),preferDirect=preferDirect
            };
        }

        internal bool Allows(ServiceInfo line)=>line!=null&&(excludeLine<=0||line.id!=excludeLine)&&
            (allowed.Length==0||Array.IndexOf(allowed,line.type)>=0);

        internal string Rejection(TransitJourney journey)
        {
            if(!Active)return null;
            if(journey==null||!journey.complete||journey.boardings<1)return "incomplete service data";
            if(maxTransfers>=0&&journey.transfers>maxTransfers)return "too many transfers";
            if(maxWalk>=0&&journey.walkMeters>maxWalk)return "total walking limit";
            foreach(var leg in journey.legs){
                if(leg.kind=="walk"){
                    if(maxLegWalk>=0&&leg.meters>maxLegWalk)return "single walk limit";
                }else if(!Allows(leg.line))
                    return excludeLine>0&&leg.line?.id==excludeLine?"excluded line":"excluded mode";
            }
            return null;
        }

        internal List<int> Select(IList<TransitJourney> journeys,int limit,bool expanded)
        {
            // The ordinary selector keeps several priorities. Preserve its
            // alternatives and reserve the first slot for the fastest direct
            // option, even when the direct ride has an unusually long wait.
            var order=TransitLogic.SelectJourneys(journeys,limit,expanded);
            if(!preferDirect||limit<1)return order;
            int best=-1;
            for(int i=0;i<journeys.Count;i++){
                var j=journeys[i];
                if(j.boardings==1&&j.complete&&(best<0||j.total<journeys[best].total))best=i;
            }
            if(best>=0){
                order.Remove(best);
                order.Insert(0,best);
                if(order.Count>limit)order.RemoveAt(limit);
            }
            return order;
        }
    }

    internal static class EditorRules
    {
        // Joining partial edges is legal only at the same position, heading
        // and directed lane. The identity test uses the full versioned entity.
        internal static bool Joins(bool sameTarget,float a,float b,float c,float d,float via)
        {
            if(!sameTarget||!(a>=0&&a<=1&&b>=0&&b<=1&&c>=0&&c<=1&&d>=0&&d<=1))return false;
            return Math.Abs(b-c)<.001f&&Math.Abs(b-via)<.001f&&(b-a)*(d-c)>0;
        }

        internal static int Elapsed(float seconds,int dwell)
        {
            if(!(seconds>0)||seconds>=int.MaxValue||dwell<0||dwell>86400)
                throw new ArgumentOutOfRangeException();
            return checked(Math.Max(1,(int)Math.Round(seconds))+dwell);
        }

        internal static bool Count(string kind,int count)=>
            kind=="visits"?count>=1&&count<=3:(kind=="via"||kind=="park")&&count==1;
    }
}
