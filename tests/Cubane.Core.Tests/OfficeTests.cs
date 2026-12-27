using System.Numerics;
using Cubane.Core.Office;

namespace Cubane.Core.Tests;

public class OfficeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private static OfficeAgent Agent(string id, OfficeAgentState state = OfficeAgentState.Idle, int age = 0) => new(id, state, Now.AddMinutes(-age));
    private static OfficeProject Project(string key, int agents, OfficeAgentState state = OfficeAgentState.Idle) =>
        new(key, [.. Enumerable.Range(0, agents).Select(i => Agent($"{key}-{i}", state, i))]);

    [Fact]
    public void EveryProjectWithAConversationGetsItsOwnRoom()
    {
        var plan = new OfficePlanner().Update([Project("a", 3), Project("vide", 0), Project("b", 7), Project("c", 1)]);
        Assert.Equal(["a", "b", "c"], plan.Rooms.Select(r => r.Key));
        Assert.Equal(11, plan.Rooms.SelectMany(r => r.Seats).Count(s => s.Agent is not null));
        foreach (var room in plan.Rooms)
        {
            Assert.All(room.Seats, s => Assert.True(room.Area.Contains(s.Desk.X, s.Desk.Y)));
            foreach (var other in plan.Rooms.Where(o => o != room))
                Assert.False(room.Area.MinX < other.Area.MaxX - 0.01f && other.Area.MinX < room.Area.MaxX - 0.01f && room.North == other.North);
        }
    }

    [Fact]
    public void AgentsKeepTheirSeatWhenActivityChanges()
    {
        var planner = new OfficePlanner();
        var before = planner.Update([new("a", [Agent("1"), Agent("2"), Agent("3")]), Project("b", 2)]);
        var after = planner.Update([Project("b", 2), new("a", [Agent("4", OfficeAgentState.Working), Agent("3", OfficeAgentState.Working), Agent("1")])]);
        Assert.Equal(before.Rooms.Select(r => (r.Key, r.Area)), after.Rooms.Select(r => (r.Key, r.Area)));
        Assert.Equal(before.Find("1")!.Value.Seat.Chair, after.Find("1")!.Value.Seat.Chair);
        Assert.Equal(before.Find("3")!.Value.Seat.Chair, after.Find("3")!.Value.Seat.Chair);
        Assert.Null(after.Find("2"));
        Assert.NotNull(after.Find("4"));
    }

    [Fact]
    public void AFullRoomGivesASeatToAWorkingAgentAndCountsTheOthers()
    {
        var planner = new OfficePlanner();
        planner.Update([Project("a", OfficePlanner.MaxSeats)]);
        var agents = Project("a", OfficePlanner.MaxSeats).Agents.Append(Agent("urgent", OfficeAgentState.Working)).ToList();
        var room = Assert.Single(planner.Update([new("a", agents)]).Rooms);
        Assert.Equal(1, room.HiddenAgents);
        Assert.Contains(room.Seats, s => s.Agent?.Id == "urgent");
        Assert.DoesNotContain(room.Seats, s => s.Agent?.Id == "a-11"); // la plus ancienne
    }

    [Fact]
    public void AWorkingProjectReplacesAnInactiveOneWhenTheBuildingIsFull()
    {
        var planner = new OfficePlanner();
        var projects = Enumerable.Range(0, OfficePlanner.MaxRooms).Select(i => Project($"p{i}", 1)).ToList();
        planner.Update(projects);
        projects.Add(Project("actif", 1, OfficeAgentState.Working));
        var plan = planner.Update(projects);
        Assert.Equal(OfficePlanner.MaxRooms, plan.Rooms.Count);
        Assert.Contains(plan.Rooms, r => r.Key == "actif");
        Assert.Equal(1, plan.HiddenProjects);
    }

    [Fact]
    public void AnEmptyOfficeStillHasAHall()
    {
        var plan = new OfficePlanner().Update([]);
        Assert.Empty(plan.Rooms);
        var nav = new OfficeNavigator();
        nav.Enter(plan, 1.6f);
        Assert.True(plan.Hall.Contains(nav.Position.X, nav.Position.Y));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(9)]
    public void EveryRoomAndSeatCanBeReachedOnFoot(int rooms)
    {
        var plan = new OfficePlanner().Update([.. Enumerable.Range(0, rooms).Select(i => Project($"p{i}", 1 + i * 3 % 12))]);
        foreach (var room in plan.Rooms)
        {
            var at = plan.Entrance;
            void WalkTo(Vector2 goal)
            {
                for (var i = 0; i < 2000 && Vector2.Distance(at, goal) > 0.12f; i++) at = plan.Move(at, Vector2.Normalize(goal - at) * 0.1f);
                Assert.True(Vector2.Distance(at, goal) <= 0.12f, $"{room.Key} : bloqué en {at}, but {goal}");
            }
            WalkTo(new(room.Door.X, 0));
            WalkTo(room.Door + new Vector2(0, room.North ? -1 : 1));
            Assert.Same(room, plan.RoomAt(at));
        }
        // Le trajet direct vers un poste arrive toujours à un endroit libre, d'où l'écran est visible.
        var nav = new OfficeNavigator { ReducedMotion = true };
        nav.Enter(plan, 1.6f);
        nav.SetMode(OfficeViewMode.Walk, plan);
        foreach (var room in plan.Rooms)
            foreach (var seat in room.Seats.Where(s => s.Agent is not null))
            {
                nav.GoTo(seat, plan);
                Assert.DoesNotContain(plan.Obstacles, o => o.Contains(nav.Position.X, nav.Position.Y));
                Assert.InRange(Vector2.Distance(nav.Position, seat.Chair), 0.4f, 2.2f);
                var screen = nav.Project(new(seat.Desk.X, 1.15f, seat.Desk.Y), 1.6f);
                Assert.NotNull(screen);
                Assert.InRange(screen.Value.X, -0.8f, 0.8f);
            }
    }

    [Fact]
    public void WallsStopTheVisitorEvenOnALateFrame()
    {
        var plan = new OfficePlanner().Update([Project("a", 4)]);
        var at = plan.Move(plan.Entrance, new Vector2(-50, 0));
        Assert.True(plan.Building.Contains(at.X, at.Y));
        at = plan.Move(plan.Entrance, new Vector2(0, 80));
        Assert.True(plan.Building.Contains(at.X, at.Y));
    }

    [Fact]
    public void SolidWallsHideButGlassDoesNot()
    {
        var plan = new OfficePlanner().Update([Project("a", 4), Project("b", 4), Project("c", 4)]);
        var room = plan.Rooms[0];
        var seat = room.Seats[0];
        Assert.True(plan.CanSee(new(seat.Chair.X, 0), seat.Chair));
        Assert.False(plan.CanSee(new(OfficePlanner.HallWidth - 1, seat.Chair.Y), seat.Chair));
    }

    [Theory]
    [InlineData(OfficeViewMode.Overview)]
    [InlineData(OfficeViewMode.Walk)]
    public void ProjectionAndPickingAgree(OfficeViewMode mode)
    {
        var plan = new OfficePlanner().Update([Project("a", 4), Project("b", 2)]);
        var nav = new OfficeNavigator { ReducedMotion = true };
        nav.Enter(plan, 1.6f);
        nav.SetMode(mode, plan);
        var seat = plan.Rooms[1].Seats[0];
        nav.GoTo(seat, plan);
        nav.Update(0.016f, Vector2.Zero, 0, false, plan);
        var point = nav.Project(new(seat.Chair.X, 1, seat.Chair.Y), 1.6f)!.Value;
        var hit = plan.Pick(nav.Eye, nav.Ray(point.X, point.Y, 1.6f), mode == OfficeViewMode.Overview);
        Assert.Equal(seat.Agent!.Id, hit?.Agent!.Id);
    }

    [Fact]
    public void ChangingViewIsSmoothThenSettles()
    {
        var plan = new OfficePlanner().Update([Project("a", 4)]);
        var nav = new OfficeNavigator();
        nav.Enter(plan, 1.6f);
        var start = nav.Eye;
        nav.SetMode(OfficeViewMode.Walk, plan);
        nav.Update(0.016f, Vector2.Zero, 0, false, plan);
        Assert.True(Vector3.Distance(start, nav.Eye) < 1.5f);
        Assert.InRange(nav.Overhead, 0.9f, 1);
        for (var i = 0; i < 120; i++) nav.Update(0.016f, Vector2.Zero, 0, false, plan);
        Assert.False(nav.IsMoving);
        Assert.Equal(0, nav.Overhead);
        Assert.Equal(OfficeNavigator.EyeHeight, nav.Eye.Y, 3);
    }

    [Fact]
    public void TheOverviewFramesTheWholeBuilding()
    {
        foreach (var aspect in new[] { 0.7f, 1.6f, 2.4f })
        {
            var plan = new OfficePlanner().Update([.. Enumerable.Range(0, 8).Select(i => Project($"p{i}", 6))]);
            var nav = new OfficeNavigator();
            nav.Enter(plan, aspect);
            var b = plan.Building;
            foreach (var corner in new Vector2[] { new(b.MinX, b.MinZ), new(b.MaxX, b.MinZ), new(b.MinX, b.MaxZ), new(b.MaxX, b.MaxZ) })
            {
                var p = nav.Project(new(corner.X, 0, corner.Y), aspect)!.Value;
                Assert.InRange(p.X, -1, 1);
                Assert.InRange(p.Y, -1, 1);
            }
        }
    }
}
