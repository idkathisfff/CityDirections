using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.UI.Binding;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Tools;
using Newtonsoft.Json;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        sealed class StreetResult
        {
            public int id;
            public string name, detail;
            [JsonIgnore] public Entity Street, Place;
            [JsonIgnore] public int Number;
        }
        readonly List<StreetResult> streets = new List<StreetResult>();
        readonly HashSet<Entity> indexedAddresses = new HashSet<Entity>();
        readonly List<Entity> addressEdges = new List<Entity>();
        EntityQuery streetQuery, placeQuery;
        ValueBinding<string> suggestions;
        string searchTerm, searchText;
        Entity[] streetEntities, placeEntities;
        int nextStreet, nextPlace, addressEdge, addressBuilding, houseNumber;

        void CreateStreetSearch()
        {
            streetQuery = GetEntityQuery(new EntityQueryDesc {
                All = new [] { ComponentType.ReadOnly<AggregateElement>() },
                None = new [] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
            placeQuery = GetEntityQuery(new EntityQueryDesc {
                All = new [] { ComponentType.ReadOnly<Building>() },
                Any = new [] {
                    ComponentType.ReadOnly<Game.UI.CustomName>(), ComponentType.ReadOnly<PublicTransportStation>(),
                    ComponentType.ReadOnly<TransportStation>(), ComponentType.ReadOnly<School>(),
                    ComponentType.ReadOnly<Hospital>(), ComponentType.ReadOnly<Park>(),
                    ComponentType.ReadOnly<PoliceStation>(), ComponentType.ReadOnly<FireStation>(),
                    ComponentType.ReadOnly<PostFacility>(), ComponentType.ReadOnly<TransportDepot>()
                },
                None = new [] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
            AddBinding(suggestions = new ValueBinding<string>(Group,"suggestions","[]"));
            AddBinding(new TriggerBinding<string>(Group,"find",BeginSearch));
        }
        void BeginSearch(string text)
        {
            searchText = (text ?? "").Trim();
            houseNumber = RouteLogic.AddressNumber(searchText,out searchTerm);
            addressEdges.Clear();
            addressEdge = -1;
            addressBuilding = 0;
        }
        void ForgetStreets()
        {
            streets.Clear(); streetEntities = placeEntities = null; nextStreet = nextPlace = 0;
            indexedAddresses.Clear(); addressEdges.Clear(); searchTerm = null;
            suggestions?.Update("[]");
        }
        void IndexAddressMatches()
        {
            if (addressEdge == -1) {
                foreach (var street in streets) {
                    if (street.Street == Entity.Null || street.name.IndexOf(searchTerm, StringComparison.OrdinalIgnoreCase)<0 ||
                        !network.Valid(street.Street) || !EntityManager.HasBuffer<AggregateElement>(street.Street)) continue;
                    var list = EntityManager.GetBuffer<AggregateElement>(street.Street,true);
                    for (int j=0;j<list.Length;j++) addressEdges.Add(list[j].m_Edge);
                }
                addressEdge = 0;
            }
            // Visit frontages of matching streets only, in small batches.
            int budget = 96;
            while (addressEdge < addressEdges.Count && budget-- > 0) {
                var edge = addressEdges[addressEdge];
                if (network.Valid(edge) && EntityManager.HasBuffer<ConnectedBuilding>(edge)) {
                    var buildings = EntityManager.GetBuffer<ConnectedBuilding>(edge,true);
                    while (addressBuilding < buildings.Length) {
                        if (--budget < 0) return;
                        var building = buildings[addressBuilding++].m_Building;
                        if (indexedAddresses.Contains(building) ||
                            !network.Address(building,out string road,out int number) || number != houseNumber) continue;
                        indexedAddresses.Add(building);
                        streets.Add(new StreetResult { id=streets.Count, Place=building, Number=number,
                            name=number+" "+road, detail="Street address" });
                    }
                }
                addressEdge++; addressBuilding=0;
            }
        }
        void UpdateStreetSearch()
        {
            if (searchTerm == null) return;
            if (streetEntities == null) {
                using (var current = streetQuery.ToEntityArray(Allocator.TempJob)) streetEntities = current.ToArray();
                using (var places = placeQuery.ToEntityArray(Allocator.TempJob)) placeEntities = places.ToArray();
            }
            // Resolve names gradually so search does not localize the whole city in one frame.
            int stop = math.min(nextStreet + 100, streetEntities.Length);
            while (nextStreet < stop) {
                var street = streetEntities[nextStreet++];
                if (!network.Valid(street) || !EntityManager.HasBuffer<AggregateElement>(street)) continue;
                var elements = EntityManager.GetBuffer<AggregateElement>(street,true);
                if (elements.Length == 0) continue;
                var edge = elements[elements.Length/2].m_Edge;
                if (!network.Valid(edge) || !EntityManager.HasComponent<Road>(edge)) continue;
                var label = network.Label(street, "");
                if (label != "") streets.Add(new StreetResult { id = streets.Count, Street = street, name = label, detail="Street" });
            }
            int placeStop = math.min(nextPlace + 32,placeEntities.Length);
            while (nextPlace < placeStop) {
                var place = placeEntities[nextPlace++];
                if (!network.Valid(place) || !EntityManager.HasComponent<Building>(place)) continue;
                bool station=network.IsStation(place);
                string label=station?network.BuildingPin(place)?.Name:network.Label(place,"");
                if(string.IsNullOrWhiteSpace(label))continue;
                string detail=network.Address(place,out var road,out var number)?number+" "+road:"Place";
                if (detail==label) detail="Place";
                if(station)detail=detail=="Place"?"Station":"Station · "+detail;
                streets.Add(new StreetResult { id=streets.Count,Place=place,name=label,detail=detail });
            }
            bool complete = nextStreet==streetEntities.Length && nextPlace==placeEntities.Length;
            if (complete && houseNumber>0) {
                IndexAddressMatches();
                complete = addressEdge>=addressEdges.Count;
            }
            var result = new List<StreetResult>();
            foreach (var street in streets) {
                if (street.Number!=houseNumber) continue;
                int offset = houseNumber==0 ? 0 : street.name.IndexOf(' ')+1;
                int match = street.name.IndexOf(searchTerm, offset, StringComparison.OrdinalIgnoreCase);
                if (match < 0) continue;
                int i=0;
                for (;i<result.Count;i++) {
                    int other = result[i].name.IndexOf(searchTerm,offset,StringComparison.OrdinalIgnoreCase);
                    if (match<other || (match==other && street.name.Length<result[i].name.Length)) break;
                }
                if (i<6) result.Insert(i,street);
                if (result.Count>6) result.RemoveAt(6);
            }
            suggestions.Update(JsonConvert.SerializeObject(new { term = searchText, items = result, complete }));
            if (complete) searchTerm = null;
        }
        void ChooseStreet(int key)
        {
            int id = key / 2;
            if (key < 0 || id >= streets.Count) return;
            var item = streets[id];
            if (network.Valid(item.Place) && EntityManager.HasComponent<Building>(item.Place)) {
                var pin=network.BuildingPin(item.Place);
                if(pin!=null) {
                    SetPin(key%2,pin);
                    return;
                }
            }
            if (network.Valid(item.Street) && EntityManager.HasBuffer<AggregateElement>(item.Street)) {
                var elements = EntityManager.GetBuffer<AggregateElement>(item.Street,true);
                if (elements.Length > 0) {
                    var edge = elements[elements.Length / 2].m_Edge;
                    if (network.Valid(edge) && EntityManager.HasComponent<Curve>(edge)) {
                        float3 center = MathUtils.Position(EntityManager.GetComponentData<Curve>(edge).m_Bezier, .5f);
                        SetPin(key % 2, new Pin { Edge = edge, Position = center, Name = item.name });
                        return;
                    }
                }
            }
            ForgetStreets(); notice = "This place changed. Search for it again.";
        }
    }
}
