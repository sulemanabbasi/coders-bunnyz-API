using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;
using CoderBunny_API1.Data;
using Microsoft.EntityFrameworkCore;
using System.Linq;

namespace CoderBunny_API1.Hubs
{
    public class GameHub : Hub
    {
        private readonly AppDbContext _db;

        public GameHub(AppDbContext db)
        {
            _db = db;
        }

        // =========================================================
        // JOIN ROOM (MAIN FIXED VERSION)
        // =========================================================
        public async Task JoinRoom(string roomCode)
        {
            if (string.IsNullOrEmpty(roomCode))
                return;

            roomCode = roomCode.ToLower().Trim();

            // Add user to SignalR group
            await Groups.AddToGroupAsync(Context.ConnectionId, roomCode);

            // Get game
            var game = await _db.Game
                .FirstOrDefaultAsync(g => g.RoomCode.ToLower() == roomCode);

            if (game == null)
            {
                await Clients.Caller.SendAsync("error", "Game not found");
                return;
            }

            // Get latest players
            var players = await _db.GamePlayers
                .Where(p => p.GameId == game.GameId)
                .Select(p => new
                {
                    playerId = p.PlayerId,
                    name = p.Player.PlayerName ?? "",
                    image = p.Player.PlayerImage ?? "bunny1.png",
                    position = p.CurrentPosition ?? 0,
                    direction = p.Direction ?? "right",
                    isReady = false
                })
                .ToListAsync();

            // ✅ Sirf group ko bhejo — caller bhi group mein hai
            await Clients.Group(roomCode).SendAsync("playersUpdated", players);
            // confirm join only to caller
            await Clients.Caller.SendAsync("joinedRoom", roomCode);
        }

        // =========================================================
        // LEAVE ROOM
        // =========================================================
        public async Task LeaveRoom(string roomCode)
        {
            if (string.IsNullOrEmpty(roomCode))
                return;

            roomCode = roomCode.ToLower().Trim();

            await Groups.RemoveFromGroupAsync(Context.ConnectionId, roomCode);

            await Clients.Group(roomCode).SendAsync("playerLeft", Context.ConnectionId);
        }

        // =========================================================
        // READY STATUS UPDATE (FUTURE MULTIPLAYER SUPPORT)
        // =========================================================
        public async Task UpdateReady(string roomCode, object players)
        {
            if (string.IsNullOrEmpty(roomCode))
                return;

            roomCode = roomCode.ToLower().Trim();

            await Clients.Group(roomCode).SendAsync("playersUpdated", players);
        }

        // =========================================================
        // START GAME
        // =========================================================
        public async Task StartGame(string roomCode)
        {
            if (string.IsNullOrEmpty(roomCode))
                return;

            roomCode = roomCode.ToLower().Trim();

            await Clients.Group(roomCode).SendAsync("gameStarted");
        }
    }
}