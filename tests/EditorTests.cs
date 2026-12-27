using System;
using System.Collections.Generic;
using CityDirections;

internal static class EditorTests
{
    static int n;
    static void Check(bool truth,string what)
    {
        if(!truth)throw new Exception("Editor regression: "+what);
        n++;
    }
    static TransitJourney Trip(string[] modes,int walk,int wait=0)
    {
        var j=new TransitJourney();
        for(int i=0;i<modes.Length;i++){
            j.Add(new TransitLeg{kind="walk",meters=walk,seconds=walk});
            j.Add(new TransitLeg{kind="ride",seconds=90,wait=wait,
                stops=new List<StopInfo>{new StopInfo{id=i*2+1},new StopInfo{id=i*2+2}},
                line=new ServiceInfo{id=42+i,type=modes[i],active=true}});
        }
        return j;
    }
    internal static void Run()
    {
        var changes=Trip(new[]{"Bus","Tram"},150);
        var express=Trip(new[]{"Train"},100,1000);
        var data=new List<TransitJourney>{changes,express};
        var original=new TransitPreferences();
        Check(!original.Active&&original.Rejection(changes)==null,"ordinary search unaffected");
        Check(original.Select(data,1,false)[0]==0,"fastest by default");
        var pref=new TransitPreferences{allowed=new[]{"Bus","Tram"},maxTransfers=1,maxWalk=300,maxLegWalk=150};
        Check(pref.Rejection(changes)==null,"walking and transfer limits are inclusive");
        Check(pref.Rejection(express)=="excluded mode","train excluded");
        pref.allowed[1]="Subway";
        Check(pref.Rejection(changes)=="excluded mode","disallowed last vehicle");
        pref.allowed[1]="Tram";
        var stored=pref.Copy();
        pref.allowed[1]="Train";pref.maxWalk=50;
        Check(stored.Rejection(changes)==null,"saved options independent");
        stored.maxWalk=299;
        Check(stored.Rejection(changes)=="total walking limit","total walking");
        stored.maxWalk=300;stored.maxLegWalk=149;
        Check(stored.Rejection(changes)=="single walk limit","single walk");
        stored.maxLegWalk=150;stored.maxTransfers=0;
        Check(stored.Rejection(changes)=="too many transfers","no changes allowed");
        stored.maxTransfers=1;stored.excludeLine=43;
        Check(stored.Rejection(changes)=="excluded line","second ride excluded by stable line ID");
        var direct=new TransitPreferences{preferDirect=true};
        Check(direct.Select(data,1,false)[0]==1,"direct preferred despite longer wait");
        Check(direct.Select(data,4,true).Count==2,"faster indirect retained");
        changes.complete=false;
        Check(direct.Rejection(changes)!=null,"reject unverifiable candidates");
        Check(EditorRules.Joins(true,0,.7f,.7f,1,.7f),"forward join");
        Check(EditorRules.Joins(true,1,.3f,.3f,0,.3f),"reverse geometry");
        Check(!EditorRules.Joins(true,0,.7f,.7f,0,.7f),"reversal");
        Check(!EditorRules.Joins(false,0,.7f,.7f,1,.7f),"median jump");
        Check(!EditorRules.Joins(true,0,.71f,.7f,1,.7f),"gap at through point");
        Check(!EditorRules.Joins(true,0,.7f,.7f,1,.5f),"wrong projection");
        Check(!EditorRules.Joins(true,0,.7f,float.NaN,1,.7f),"invalid position");
        for(int count=0;count<=4;count++){
            Check(EditorRules.Count("visits",count)==(count>0&&count<=3),"visit count");
            Check(EditorRules.Count("park",count)==(count==1),"parking count");
            Check(EditorRules.Count("via",count)==(count==1),"via count");
        }
        Check(EditorRules.Elapsed(45.7f,120)==166,"add dwell once");
        Check(EditorRules.Elapsed(45.7f,20)<100&&EditorRules.Elapsed(45.7f,90)>100,"parking allowance crosses departure");
        bool invalid=false;
        try{EditorRules.Elapsed(float.NaN,90);}catch(ArgumentOutOfRangeException){invalid=true;}
        Check(invalid,"no invalid totals");
        Console.WriteLine(n+" route editor checks passed");
    }
}
