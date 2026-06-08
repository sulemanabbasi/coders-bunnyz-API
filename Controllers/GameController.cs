using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using CoderBunny_API1.Hubs;
using CoderBunny_API1.Data;
using CoderBunny_API1.Models;

namespace CoderBunny_API1.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class GameController : ControllerBase
    {
        private readonly IHubContext<GameHub> _hub;
        private readonly AppDbContext _db;
        public GameController(AppDbContext db, IHubContext<GameHub> hub)
        {
            _db = db;
            _hub = hub;
        }
        // ─── Thread-safe dice ────────────────────────────────────────────────
        private static readonly Random _rnd = new Random();
        private static readonly object _rndLock = new object();

        private int RollDiceValue()
        {
            lock (_rndLock)
            {
                return _rnd.Next(1, 4); 
            }
        }

        // ─── Safe SignalR broadcast ───────────────────────────────────────────
        private async Task Broadcast(string? roomCode, string method, object data)
        {
            if (_hub == null || string.IsNullOrWhiteSpace(roomCode)) return;

            roomCode = roomCode?.ToLower().Trim();

            try
            {
                switch (method)
                {
                    case "gameStarted":
                        await _hub.Clients.Group(roomCode).SendAsync("gameStarted", data); break;
                    case "gamePaused":
                        await _hub.Clients.Group(roomCode).SendAsync("gamePaused", data); break;
                    case "gameResumed":
                        await _hub.Clients.Group(roomCode).SendAsync("gameResumed", data); break;
                    case "GameEnded":
                        await _hub.Clients.Group(roomCode).SendAsync("GameEnded", data); break;
                    case "GameRestarted":
                        await _hub.Clients.Group(roomCode).SendAsync("GameRestarted", data); break;
                    case "gameCompleted":
                        await _hub.Clients.Group(roomCode).SendAsync("gameCompleted", data); break;
                    case "diceRolled":
                        await _hub.Clients.Group(roomCode).SendAsync("diceRolled", data); break;
                    case "playerMoved":
                        await _hub.Clients.Group(roomCode).SendAsync("playerMoved", data); break;
                    case "turnChanged":
                        await _hub.Clients.Group(roomCode).SendAsync("turnChanged", data); break;
                    case "MoveUndone":
                        await _hub.Clients.Group(roomCode).SendAsync("MoveUndone", data); break;
                    case "PlayerJoined":
                        await _hub.Clients.Group(roomCode).SendAsync("PlayerJoined", data); break;
                    case "playersUpdated":
                        await _hub.Clients.Group(roomCode).SendAsync("playersUpdated", data); break;
                    case "playerLeft":
                        await _hub.Clients.Group(roomCode).SendAsync("playerLeft", data); break;
                }
            }
            catch { /* Never let SignalR crash the API response */ }
        }

        // =====================================================================
        // Solo GAME
        // =====================================================================
        [HttpPost("SoloGame")]
        public async Task<IActionResult> SoloGame(
            string difficulty,
            string gameStatus,
            [FromQuery] int[]? playerIds = null)
        {
            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    Game g;
                    List<int> players;

                    // ✅ CASE 1: SOLO / OLD FLOW (playerIds aaye)
                    if (playerIds != null && playerIds.Length > 0)
                    {
                        if (playerIds.Length != playerIds.Distinct().Count())
                            return BadRequest("Player ID duplication conflict");

                        g = new Game
                        {
                            DifficultyLevel = difficulty,
                            NumberOfPlayers = playerIds.Length,
                            GameStatus = gameStatus,
                            RoomCode = GenerateRoomCode()
                        };

                        _db.Game.Add(g);
                        await _db.SaveChangesAsync();

                        players = playerIds.ToList();
                    }
                    else
                    {
                        // ✅ CASE 2: MULTIPLAYER FLOW (DB se players uthao)
                        g = _db.Game
                            .OrderByDescending(x => x.GameId)
                            .FirstOrDefault(x => x.GameStatus == "Waiting");

                        if (g == null)
                            return BadRequest("No waiting game found");

                        players = _db.GamePlayers
                            .Where(p => p.GameId == g.GameId)
                            .Select(p => p.PlayerId)
                            .ToList();

                        if (players == null || players.Count == 0)
                            return BadRequest("No players joined");

                        g.DifficultyLevel = difficulty;
                        g.NumberOfPlayers = players.Count;
                        g.GameStatus = gameStatus;
                    }

                    // ✅ Cards
                    var allCardIds = _db.CardMaster
                                        .Select(c => c.CardId)
                                        .ToList();

                    int order = 1;

                    foreach (int pid in players)
                    {
                        // 👉 Solo case: insert
                        if (playerIds != null && playerIds.Length > 0)
                        {
                            _db.GamePlayers.Add(new GamePlayers
                            {
                                GameId = g.GameId,
                                PlayerId = pid,
                                PlayerOrder = order,
                                CurrentPosition = 64,
                                Direction = "up",
                                IsActive = true,
                                HasEatenCarrot = false
                            });
                        }
                        else
                        {
                            // 👉 Multiplayer: update existing
                            var existingPlayer = _db.GamePlayers
                                .FirstOrDefault(p => p.GameId == g.GameId && p.PlayerId == pid);

                            if (existingPlayer != null)
                            {
                                existingPlayer.PlayerOrder = order;
                                existingPlayer.CurrentPosition = 64;
                                existingPlayer.Direction = "up";
                                existingPlayer.IsActive = true;
                                existingPlayer.HasEatenCarrot = false;
                            }
                        }

                        // ✅ Turn
                        _db.GameTurn.Add(new GameTurn
                        {
                            GameId = g.GameId,
                            CurrentPlayerId = pid,
                            TurnNumber = order
                        });

                        // ✅ Cards assign
                        foreach (int cardId in allCardIds)
                        {
                            _db.PlayerCard.Add(new PlayerCard
                            {
                                PlayerId = pid,
                                GameId = g.GameId,
                                CardId = cardId,
                                Quantity = 10
                            });
                        }

                        order++;
                    }

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();

                    await Broadcast(g.RoomCode, "gameStarted", new
                    {
                        gameId = g.GameId,
                        roomCode = g.RoomCode
                    });

                    return Ok(new
                    {
                        message = "Game Started Successfully",
                        gameId = g.GameId,
                        roomCode = g.RoomCode
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }
        private int GetStartingPosition(int playerOrder)
        {
            return playerOrder switch
            {
                1 => 64,
                2 => 16,
                3 => 70,
                4 => 10,
                _ => 64
            };
        }
        private string GetStartingDirection(int playerOrder)
        {
            return playerOrder switch
            {
                1 => "up",
                2 => "down",
                3 => "up",
                4 => "down",
                _ => "up"
            };
        }
        [HttpPost("StartGame")]
        public async Task<IActionResult> StartGame(string roomCode)
        {
            roomCode = roomCode?.ToLower().Trim();

            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    var game = _db.Game
                        .FirstOrDefault(g => g.RoomCode == roomCode);

                    if (game == null)
                        return NotFound("Room not found");

                    if (game.GameStatus == "Running")
                        return BadRequest("Game already started");

                    if (game.GameStatus == "Completed")
                        return BadRequest("Game already completed");

                    var players = _db.GamePlayers
                        .Where(p => p.GameId == game.GameId)
                        .ToList();

                    if (players == null || players.Count == 0)
                        return BadRequest("No players joined this game");

                    var allCardIds = _db.CardMaster
                        .Select(c => c.CardId)
                        .ToList();

                    // ✅ Pehle existing turns delete karo — duplicate prevention
                    var existingTurns = _db.GameTurn.Where(t => t.GameId == game.GameId).ToList();
                    _db.GameTurn.RemoveRange(existingTurns);
                    await _db.SaveChangesAsync();

                    game.GameStatus = "Running";
                    game.NumberOfPlayers = players.Count;

                    int order = 1;
                    foreach (var player in players)
                    {
                        player.PlayerOrder = order;
                        player.CurrentPosition = GetStartingPosition(order);
                        player.Direction = GetStartingDirection(order);
                        player.IsActive = true;
                        player.HasEatenCarrot = false;

                        _db.GameTurn.Add(new GameTurn
                        {
                            GameId = game.GameId,
                            CurrentPlayerId = player.PlayerId,
                            TurnNumber = order
                        });

                        foreach (int cardId in allCardIds)
                        {
                            bool alreadyExists = _db.PlayerCard.Any(pc =>
                                pc.PlayerId == player.PlayerId &&
                                pc.GameId == game.GameId &&
                                pc.CardId == cardId);

                            if (!alreadyExists)
                            {
                                _db.PlayerCard.Add(new PlayerCard
                                {
                                    PlayerId = player.PlayerId,
                                    GameId = game.GameId,
                                    CardId = cardId,
                                    Quantity = 10
                                });
                            }
                        }

                        order++;
                    }

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();

                    // ✅ PlayerOrder map — playerId string → order int
                    var playerOrderMap = players.ToDictionary(
                        p => p.PlayerId.ToString(),
                        p => (object)(p.PlayerOrder ?? 1)
                    );

                    await Broadcast(game.RoomCode, "gameStarted", new
                    {
                        gameId = game.GameId,
                        roomCode = game.RoomCode,
                        playerOrders = playerOrderMap
                    });

                    return Ok(new
                    {
                        message = "Game Started Successfully",
                        gameId = game.GameId,
                        roomCode = game.RoomCode
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }

        [HttpGet("GetCurrentTurn")]
        public IActionResult GetCurrentTurn(int gameId)
        {
            var currentTurn = _db.GameTurn
                .AsNoTracking()
                .Where(t => t.GameId == gameId)
                .OrderBy(t => t.TurnNumber)
                .FirstOrDefault();

            if (currentTurn == null)
                return NotFound("No turn found");

            var player = _db.GamePlayers
                .AsNoTracking()
                .FirstOrDefault(p => p.GameId == gameId && p.PlayerId == currentTurn.CurrentPlayerId);

            return Ok(new
            {
                currentPlayerId = currentTurn.CurrentPlayerId,
                currentPlayerOrder = player?.PlayerOrder ?? 1
            });
        }

        // =====================================================================
        // CREATE GAME
        // =====================================================================
        [HttpPost("CreateGame")]
        public async Task<IActionResult> CreateGame(string playerName = "Host")
        {
            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    var game = new Game
                    {
                        DifficultyLevel = null,
                        NumberOfPlayers = 1,
                        GameStatus = "Waiting",
                        RoomCode = GenerateRoomCode()
                    };

                    _db.Game.Add(game);
                    await _db.SaveChangesAsync();

                    // 🔥 CREATE HOST PLAYER (IMPORTANT)
                    var player = new Player
                    {
                        PlayerName = playerName,
                        PlayerImage = "bunny1.png"
                    };

                    _db.Player.Add(player);
                    await _db.SaveChangesAsync();

                    var gamePlayer = new GamePlayers
                    {
                        GameId = game.GameId,
                        PlayerId = player.PlayerId,
                        CurrentPosition = 0,
                        Direction = "Right"
                    };

                    _db.GamePlayers.Add(gamePlayer);
                    await _db.SaveChangesAsync();

                    // 🔥 FULL PLAYERS LIST
                    var players = _db.GamePlayers
                        .Where(p => p.GameId == game.GameId)
                        .Select(p => new
                        {
                            playerId = p.Player.PlayerId,
                            name = p.Player.PlayerName,
                            image = p.Player.PlayerImage,
                            position = p.CurrentPosition,
                            direction = p.Direction,
                            isReady = false
                        })
                        .ToList();

                    await tx.CommitAsync();

                    // 🔥 SEND SAME EVENT AS JOIN (IMPORTANT)
                    await _hub.Clients.Group(game.RoomCode).SendAsync("playersUpdated", players);

                    return Ok(new
                    {
                        message = "Game Created Successfully",
                        gameId = game.GameId,
                        roomCode = game.RoomCode,
                        playerId = player.PlayerId,
                        players = players,
                        isHost = true   
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }

        // join game so other players can join
        // =====================================================================
        // JOIN GAME
        // =====================================================================
        [HttpPost("JoinGame")]
        public async Task<IActionResult> JoinGame(string roomCode, string playerName)
        {
            try
            {
                roomCode = roomCode?.ToLower().Trim();

                var game = _db.Game.FirstOrDefault(g => g.RoomCode == roomCode);

                if (game == null)
                    return NotFound("Game not found");

                if (game.GameStatus != "Waiting")
                    return BadRequest("Game already started");

                int playerCount = _db.GamePlayers.Count(p => p.GameId == game.GameId);

                // ✅ Max 4 players
                if (playerCount >= 4)
                    return BadRequest("Room is full");

                // ✅ Create new player
                var newPlayer = new Player
                {
                    PlayerName = playerName,
                    PlayerImage = "bunny1.png"
                };

                _db.Player.Add(newPlayer);
                await _db.SaveChangesAsync();

                // ✅ Add into game
                var gamePlayer = new GamePlayers
                {
                    GameId = game.GameId,
                    PlayerId = newPlayer.PlayerId,
                    PlayerOrder = playerCount + 1,
                    CurrentPosition = 0,
                    Direction = "right",
                    IsActive = true,
                    HasEatenCarrot = false
                };

                _db.GamePlayers.Add(gamePlayer);

                game.NumberOfPlayers = playerCount + 1;

                await _db.SaveChangesAsync();

                // ✅ Full updated players list
                var players = _db.GamePlayers
                    .Where(p => p.GameId == game.GameId)
                    .Select(p => new
                    {
                        playerId = p.Player.PlayerId,
                        name = p.Player.PlayerName,
                        image = p.Player.PlayerImage,
                        position = p.CurrentPosition,
                        direction = p.Direction,
                        isReady = false
                    })
                    .ToList();

                // ✅ SignalR update
                await Broadcast(game.RoomCode, "playersUpdated", players);

                return Ok(new
                {
                    message = "Joined Successfully",
                    gameId = game.GameId,
                    roomCode = game.RoomCode,
                    playerId = newPlayer.PlayerId,
                    players = players,
                    isHost = false
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500,
                    ex.InnerException?.InnerException?.Message ?? ex.Message);
            }
        }

        // =====================================================================
        // GET PAUSED GAMES
        // =====================================================================
        [HttpGet("GetPausedGames")]
        public IActionResult GetPausedGames()
        {
            var games = _db.Game
                .Where(g => g.GameStatus == "gamePaused")
                .Join(_db.GamePlayers,
                    g => g.GameId,
                    gp => gp.GameId,
                    (g, gp) => new
                    {
                        gameId = g.GameId,
                        roomCode = g.RoomCode,
                        playerId = gp.PlayerId
                    })
                .ToList();

            return Ok(games);
        }

        // =====================================================================
        // RESUME GAME
        // =====================================================================
        [HttpPost("ResumeGame")]
        public async Task<IActionResult> ResumeGame(int gameId)
        {
            var game = _db.Game.FirstOrDefault(x => x.GameId == gameId);
            if (game == null)
                return NotFound("Game Not Found");
            if (game.GameStatus == "Completed")
                return BadRequest("Game already ended");

            game.GameStatus = "Running";
            await _db.SaveChangesAsync();

            await Broadcast(game.RoomCode, "gameResumed", new { gameId = game.GameId });
            return Ok("Running");
        }

        // =====================================================================
        // PAUSE GAME
        // =====================================================================
        [HttpPost("PauseGame")]
        public async Task<IActionResult> PauseGame(int gameId)
        {
            var game = _db.Game.FirstOrDefault(x => x.GameId == gameId);
            if (game == null) return NotFound("Game Not Found");
            if (game.GameStatus == "Completed") return BadRequest("Game already ended");

            game.GameStatus = "gamePaused";
            await _db.SaveChangesAsync();

            // ✅ Yeh broadcast already hai — sab ko milega
            await Broadcast(game.RoomCode, "gamePaused", new { gameId = game.GameId });
            return Ok(new { message = "Game Paused" });
        }
        // =====================================================================
        // END GAME
        // =====================================================================
        [HttpPost("EndGame")]
        public async Task<IActionResult> EndGame(int gameId, int playerId)
        {
            var game = _db.Game.FirstOrDefault(x => x.GameId == gameId);
            if (game == null) return NotFound("Game Not Found");

            var leavingPlayer = _db.GamePlayers
                .FirstOrDefault(p => p.GameId == gameId && p.PlayerId == playerId);

            if (leavingPlayer != null)
                leavingPlayer.IsActive = false;

            // ✅ Player info for broadcast
            var leavingPlayerInfo = _db.Player
                .FirstOrDefault(p => p.PlayerId == playerId);

            // ✅ Active players count
            var activePlayers = _db.GamePlayers
                .Where(p => p.GameId == gameId && p.IsActive == true)
                .ToList();

            if (activePlayers.Count <= 1)
            {
                // ✅ 1 ya 0 player — game end
                game.GameStatus = "Completed";
                await _db.SaveChangesAsync();

                await Broadcast(game.RoomCode, "playerLeft", new
                {
                    playerId = playerId,
                    playerName = leavingPlayerInfo?.PlayerName ?? "A player",
                    remainingPlayers = activePlayers.Count
                });

                await Broadcast(game.RoomCode, "GameEnded", new { gameId = game.GameId });
            }
            else
            {
                // ✅ 2+ players — game continue
                // Turn queue se remove karo
                var playerTurn = _db.GameTurn
                    .FirstOrDefault(t => t.GameId == gameId && t.CurrentPlayerId == playerId);
                if (playerTurn != null)
                    _db.GameTurn.Remove(playerTurn);

                // Renumber turns
                var remainingTurns = _db.GameTurn
                    .Where(t => t.GameId == gameId)
                    .OrderBy(t => t.TurnNumber)
                    .ToList();

                int n = 1;
                foreach (var t in remainingTurns) t.TurnNumber = n++;

                await _db.SaveChangesAsync();

                await Broadcast(game.RoomCode, "playerLeft", new
                {
                    playerId = playerId,
                    playerName = leavingPlayerInfo?.PlayerName ?? "A player",
                    remainingPlayers = activePlayers.Count
                });

                await BroadcastNextTurn(game.RoomCode, gameId);
            }

            return Ok(new { message = "Left Successfully" });
        }
        // =====================================================================
        // RESTART GAME
        // =====================================================================
        [HttpPost("RestartGame")]
        public async Task<IActionResult> RestartGame(int gameId)
        {
            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    var game = _db.Game.FirstOrDefault(g => g.GameId == gameId);
                    if (game == null)
                        return NotFound("Game not found");

                    // 1. Delete card usages for this game's moves
                    var moveIds = _db.GameMove
                                     .Where(m => m.GameId == gameId)
                                     .Select(m => m.MoveId)
                                     .ToList();

                    var cardUsages = _db.PlayerCardUsage
                                        .Where(c => moveIds.Contains(c.MoveId))
                                        .ToList();
                    _db.PlayerCardUsage.RemoveRange(cardUsages);

                    // 2. Delete moves
                    var moves = _db.GameMove.Where(m => m.GameId == gameId).ToList();
                    _db.GameMove.RemoveRange(moves);

                    // 3. Reset player positions — color-based
                    var players = _db.GamePlayers
                                      .Where(p => p.GameId == gameId)
                                      .OrderBy(p => p.PlayerOrder)
                                      .ToList();

                    int order = 1;
                    foreach (var player in players)
                    {
                        player.CurrentPosition = GetStartingPosition(order);
                        player.Direction = GetStartingDirection(order);
                        player.HasEatenCarrot = false;
                        order++;
                    }

                    // 4. Reset player cards
                    var playerCards = _db.PlayerCard
                                         .Where(pc => pc.GameId == gameId)
                                         .ToList();
                    foreach (var card in playerCards)
                        card.Quantity = 10;

                    // 5. Rebuild turn order from scratch
                    var oldTurns = _db.GameTurn.Where(t => t.GameId == gameId).ToList();
                    _db.GameTurn.RemoveRange(oldTurns);
                    await _db.SaveChangesAsync();

                    order = 1;
                    foreach (var player in players)
                    {
                        _db.GameTurn.Add(new GameTurn
                        {
                            GameId = gameId,
                            CurrentPlayerId = player.PlayerId,
                            TurnNumber = order++
                        });
                    }

                    // 6. Reset game status
                    game.GameStatus = "Running";

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();

                    await Broadcast(game.RoomCode, "GameRestarted", new { gameId = gameId });

                    return Ok(new
                    {
                        message = "Game restarted successfully",
                        gameId = gameId
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }
        // =====================================================================
        // GET GAME STATE
        // =====================================================================
        [HttpGet("GetGameState")]
        public IActionResult GetGameState(int gameId)
        {
            var status = _db.Game
                            .Where(x => x.GameId == gameId)
                            .Select(x => x.GameStatus)
                            .FirstOrDefault();

            if (status == null)
                return NotFound("Game Not Found");

            return Ok(status);
        }

        // =====================================================================
        // ROLL DICE
        // =====================================================================
        [HttpPost("RollDice")]
        public async Task<IActionResult> RollDice([FromBody] GameMoveRequest request)
        {
            if (request == null)
                return BadRequest("Invalid request data.");

            var game = _db.Game.FirstOrDefault(g => g.GameId == request.GameId);
            if (game == null)
                return NotFound("Game not found.");

            if (game.GameStatus != "Running")
                return BadRequest("Game is not currently running.");

            // Verify player is active in this game
            var playerInGame = _db.GamePlayers.FirstOrDefault(gp =>
                gp.GameId == request.GameId &&
                gp.PlayerId == request.PlayerId &&
                gp.IsActive == true);

            if (playerInGame == null)
                return BadRequest("Player does not belong to this game");

            // Enforce turn order
            var currentTurn = _db.GameTurn
                .Where(t => t.GameId == request.GameId)
                .OrderBy(t => t.TurnNumber)
                .FirstOrDefault();

            if (currentTurn == null)
                return BadRequest("No active turn found.");

            if (currentTurn.CurrentPlayerId != request.PlayerId)
                return BadRequest("Not your turn");

            // Player must have submitted cards for their previous move first
            var lastMove = _db.GameMove
                .Where(m => m.GameId == request.GameId &&
                            m.PlayerId == request.PlayerId)
                .OrderByDescending(m => m.SequenceId)
                .FirstOrDefault();

            if (lastMove != null)
            {
                bool cardsUsed = _db.PlayerCardUsage
                                    .Any(u => u.MoveId == lastMove.MoveId);
                if (!cardsUsed)
                    return BadRequest("You must use cards before rolling dice again");
            }

            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    int diceValue = RollDiceValue();

                    var gameMove = new GameMove
                    {
                        GameId = request.GameId,
                        PlayerId = request.PlayerId,
                        DiceValue = diceValue,
                        SequenceId = GetNextSequenceId(request.GameId, request.PlayerId),
                        MoveTime = DateTime.Now
                    };

                    _db.GameMove.Add(gameMove);
                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();

                    await Broadcast(game.RoomCode, "diceRolled", new
                    {
                        playerId = request.PlayerId,
                        diceValue = diceValue,
                        moveId = gameMove.MoveId
                    });

                    return Ok(new
                    {
                        gameMove.MoveId,
                        gameMove.DiceValue
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }


        private int GetCarrotPosition(int playerOrder)
        {
            return playerOrder switch
            {
                1 => 24,  // greencarrot  X:6, Y:2
                2 => 60,  // redcarrot    X:6, Y:6
                3 => 56,  // purplecarrot X:2, Y:6
                4 => 20,  // bluecarrot   X:2, Y:2
                _ => 20
            };
        }

        // =====================================================================
        // MOVE PLAYER
        // =====================================================================
        [HttpPost("MovePlayer")]
        public async Task<IActionResult> MovePlayer(int moveId)
        {
            var move = _db.GameMove.FirstOrDefault(m => m.MoveId == moveId);
            if (move == null)
                return NotFound("Move not found");

            var player = _db.GamePlayers.FirstOrDefault(p =>
                p.GameId == move.GameId &&
                p.PlayerId == move.PlayerId &&
                p.IsActive == true);

            if (player == null)
                return NotFound("Player not found");

            var game = _db.Game.FirstOrDefault(g => g.GameId == move.GameId);
            if (game == null)
                return NotFound("Game not found");

            if (game.GameStatus != "Running")
                return BadRequest("Game is not currently running.");

            var usedCards = _db.PlayerCardUsage
                .Where(u => u.MoveId == moveId)
                .ToList();

            if (usedCards.Count == 0)
                return BadRequest("No cards used for this move");

            if (player.CurrentPosition == null) player.CurrentPosition = 64;
            if (string.IsNullOrEmpty(player.Direction)) player.Direction = "up";

            int oldPosition = player.CurrentPosition.Value;
            string direction = player.Direction;
            int currentPosition = oldPosition;
            bool blocked = false;

            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    int i = 0;

                    while (i < usedCards.Count)
                    {
                        if (blocked) break;

                        var card = usedCards[i];

                        string cardName = _db.CardMaster
                            .Where(c => c.CardId == card.CardId)
                            .Select(c => c.CardName)
                            .FirstOrDefault()
                            ?.ToLower()
                            ?.Trim() ?? "";

                        if (cardName == "loop2" || cardName == "loop3" || cardName == "loop4")
                        {
                            int loopCount = cardName == "loop2" ? 2 : cardName == "loop3" ? 3 : 4;

                            var loopCards = new List<int>();
                            int j = i + 1;

                            while (j < usedCards.Count)
                            {
                                int nextCardId = usedCards[j].CardId;

                                string nextName = _db.CardMaster
                                    .Where(c => c.CardId == nextCardId)
                                    .Select(c => c.CardName)
                                    .FirstOrDefault()
                                    ?.ToLower()
                                    ?.Trim() ?? "";

                                if (nextName == "loop2" || nextName == "loop3" || nextName == "loop4")
                                    break;

                                loopCards.Add(nextCardId);
                                j++;
                            }

                            for (int repeat = 0; repeat < loopCount; repeat++)
                            {
                                foreach (var loopCardId in loopCards)
                                {
                                    if (blocked) break;

                                    ApplyCardMove(
                                        loopCardId,
                                        move,
                                        player,
                                        oldPosition,
                                        ref currentPosition,
                                        ref direction,
                                        ref blocked
                                    );
                                }
                            }

                            i = j;
                        }
                        else
                        {
                            ApplyCardMove(
                                card.CardId,
                                move,
                                player,
                                oldPosition,
                                ref currentPosition,
                                ref direction,
                                ref blocked
                            );

                            i++;
                        }
                    }

                    if (blocked)
                    {
                        player.Direction = direction;
                        move.FromX = oldPosition;
                        move.ToX = oldPosition;

                        await _db.SaveChangesAsync();
                        AdvanceTurn(move.GameId, move.PlayerId);
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        await Broadcast(game.RoomCode, "playerMoved", new
                        {
                            playerId = player.PlayerId,
                            newPosition = oldPosition,
                            direction = direction,
                            blocked = true
                        });

                        await BroadcastNextTurn(game.RoomCode, move.GameId);

                        return Ok(new
                        {
                            move.MoveId,
                            OldPosition = oldPosition,
                            NewPosition = oldPosition,
                            Direction = direction,
                            Message = "Blocked",
                            HasEatenCarrot = player.HasEatenCarrot,
                            GameStatus = game.GameStatus
                        });
                    }

                    if (currentPosition == 40)
                    {
                        if (player.HasEatenCarrot != true)
                        {
                            await tx.RollbackAsync();
                            return BadRequest("Eat your carrot before reaching destination");
                        }

                        int totalMoves = _db.GameMove.Count(m =>
                            m.GameId == move.GameId &&
                            m.PlayerId == move.PlayerId);

                        int finishPos = _db.Result.Count(r => r.GameId == move.GameId) + 1;

                        player.IsFinished = true;
                        player.FinishPosition = finishPos;
                        player.CurrentPosition = currentPosition;
                        player.Direction = direction;

                        _db.Result.Add(new Result
                        {
                            GameId = move.GameId,
                            PlayerId = player.PlayerId,
                            Position = finishPos,
                            Remarks = finishPos == 1 ? "Winner" : $"Finished #{finishPos}"
                        });

                        move.FromX = oldPosition;
                        move.ToX = currentPosition;

                        AdvanceTurn(move.GameId, move.PlayerId);

                        var allPlayers = _db.GamePlayers
                            .Where(p => p.GameId == move.GameId && p.IsActive == true)
                            .ToList();

                        bool allFinished = allPlayers.All(p => p.IsFinished);

                        if (allFinished)
                        {
                            game.GameStatus = "Completed";

                            await _db.SaveChangesAsync();
                            await tx.CommitAsync();

                            var finalResults = _db.Result
                                .Where(r => r.GameId == move.GameId)
                                .OrderBy(r => r.Position)
                                .Select(r => new
                                {
                                    playerId = r.PlayerId,
                                    position = r.Position,
                                    remarks = r.Remarks,
                                    totalMoves = _db.GameMove.Count(m =>
                                        m.GameId == move.GameId &&
                                        m.PlayerId == r.PlayerId),
                                    playerOrder = _db.GamePlayers
                                        .Where(gp => gp.GameId == move.GameId && gp.PlayerId == r.PlayerId)
                                        .Select(gp => gp.PlayerOrder)
                                        .FirstOrDefault(),
                                    playerName = _db.Player
                                        .Where(p => p.PlayerId == r.PlayerId)
                                        .Select(p => p.PlayerName)
                                        .FirstOrDefault()
                                })
                                .ToList();

                            await Broadcast(game.RoomCode, "gameCompleted", new
                            {
                                gameId = game.GameId,
                                results = finalResults
                            });

                            return Ok(new
                            {
                                GameStatus = "Completed",
                                TotalMoves = totalMoves,
                                FinishPosition = finishPos
                            });
                        }

                        int initialPosition = GetStartingPosition(player.PlayerOrder ?? 1);
                        player.CurrentPosition = initialPosition;
                        player.Direction = GetStartingDirection(player.PlayerOrder ?? 1);

                        AdvanceTurn(move.GameId, move.PlayerId);

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        await Broadcast(game.RoomCode, "playerFinished", new
                        {
                            playerId = player.PlayerId,
                            finishPosition = finishPos,
                            totalMoves = totalMoves,
                            newPosition = initialPosition
                        });

                        await Broadcast(game.RoomCode, "playerMoved", new
                        {
                            playerId = player.PlayerId,
                            newPosition = initialPosition,
                            direction = GetStartingDirection(player.PlayerOrder ?? 1),
                            blocked = false
                        });

                        await BroadcastNextTurn(game.RoomCode, move.GameId);

                        return Ok(new
                        {
                            GameStatus = "PlayerFinished",
                            TotalMoves = totalMoves,
                            FinishPosition = finishPos,
                            NewPosition = initialPosition
                        });
                    }

                    player.CurrentPosition = currentPosition;
                    player.Direction = direction;
                    move.FromX = oldPosition;
                    move.ToX = currentPosition;

                    await _db.SaveChangesAsync();

                    AdvanceTurn(move.GameId, move.PlayerId);

                    await tx.CommitAsync();

                    await Broadcast(game.RoomCode, "playerMoved", new
                    {
                        playerId = player.PlayerId,
                        newPosition = currentPosition,
                        direction = direction,
                        blocked = false
                    });

                    await BroadcastNextTurn(game.RoomCode, move.GameId);

                    return Ok(new
                    {
                        move.MoveId,
                        OldPosition = oldPosition,
                        NewPosition = currentPosition,
                        Direction = direction,
                        HasEatenCarrot = player.HasEatenCarrot,
                        GameStatus = game.GameStatus
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }
        private void ApplyCardMove(
    int cardId,
    GameMove move,
    GamePlayers player,
    int oldPosition,
    ref int currentPosition,
    ref string direction,
    ref bool blocked)
        {
            switch (cardId)
            {
                case 3: // Forward
                    {
                        int next = MoveOneStep(currentPosition, direction);

                        if (next < 0 || next > 80)
                        {
                            blocked = true;
                            return;
                        }

                        if (IsBoardBlocked(move.GameId, next))
                        {
                            blocked = true;
                            move.FromX = oldPosition;
                            move.ToX = oldPosition;
                            return;
                        }

                        if (IsTileOccupied(move.GameId, move.PlayerId, next))
                        {
                            blocked = true;
                            return;
                        }

                        currentPosition = next;

                        int myCarrotPosition = GetCarrotPosition(player.PlayerOrder ?? 1);
                        if (currentPosition == myCarrotPosition)
                            player.HasEatenCarrot = true;

                        break;
                    }

                case 1: // Jump
                    {
                        for (int step = 0; step < 2; step++)
                        {
                            int next = MoveOneStep(currentPosition, direction);

                            if (next < 0 || next > 80)
                            {
                                blocked = true;
                                return;
                            }

                            if (IsBoardBlocked(move.GameId, next))
                            {
                                blocked = true;
                                move.FromX = oldPosition;
                                move.ToX = oldPosition;
                                return;
                            }

                            if (IsTileOccupied(move.GameId, move.PlayerId, next))
                            {
                                blocked = true;
                                return;
                            }

                            currentPosition = next;

                            int myCarrotPosition = GetCarrotPosition(player.PlayerOrder ?? 1);
                            if (currentPosition == myCarrotPosition)
                                player.HasEatenCarrot = true;
                        }

                        break;
                    }

                case 2: // Right
                    direction = TurnRight(direction);
                    break;

                case 4: // Left
                    direction = TurnLeft(direction);
                    break;
            }
        }

        /*[HttpPost("MovePlayer")]
        public async Task<IActionResult> MovePlayer(int moveId)
        {
            var move = _db.GameMove.FirstOrDefault(m => m.MoveId == moveId);
            if (move == null)
                return NotFound("Move not found");

            var player = _db.GamePlayers.FirstOrDefault(p =>
                p.GameId == move.GameId &&
                p.PlayerId == move.PlayerId &&
                p.IsActive == true);
            if (player == null)
                return NotFound("Player not found");

            var game = _db.Game.FirstOrDefault(g => g.GameId == move.GameId);
            if (game == null)
                return NotFound("Game not found");

            if (game.GameStatus != "Running")
                return BadRequest("Game is not currently running.");

            // Cards must have been submitted for this move
            var usedCards = _db.PlayerCardUsage
                               .Where(u => u.MoveId == moveId)
                               .ToList();

            if (usedCards.Count == 0)
                return BadRequest("No cards used for this move");

            // Safe defaults
            if (player.CurrentPosition == null) player.CurrentPosition = 64;
            if (string.IsNullOrEmpty(player.Direction)) player.Direction = "up";

            int oldPosition = player.CurrentPosition.Value;
            string direction = player.Direction;
            int currentPosition = oldPosition;
            bool blocked = false;

            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    foreach (var card in usedCards)
                    {
                        if (blocked) break;

                        switch (card.CardId)
                        {
                            case 3: // Move 1 step forward
                                {
                                    int next = MoveOneStep(currentPosition, direction);
                                    if (next < 0 || next > 80)
                                    {
                                        blocked = true;
                                        break;
                                    }
                                    if (IsBoardBlocked(move.GameId, next))
                                    {
                                        blocked = true;
                                        move.FromX = oldPosition;
                                        move.ToX = oldPosition;
                                        break;
                                    }
                                    if (IsTileOccupied(move.GameId, move.PlayerId, next))
                                        return BadRequest("Tile already occupied");

                                    currentPosition = next;
                                    // ✅ Har player ki apni carrot position
                                    int myCarrotPosition = GetCarrotPosition(player.PlayerOrder ?? 1);
                                    if (currentPosition == myCarrotPosition) player.HasEatenCarrot = true; break;
                                }

                            case 1: // Move 2 steps forward
                                {
                                    for (int step = 0; step < 2; step++)
                                    {
                                        int next = MoveOneStep(currentPosition, direction);
                                        if (next < 0 || next > 80)
                                        {
                                            blocked = true;
                                            break;
                                        }
                                        if (IsBoardBlocked(move.GameId, next))
                                        {
                                            blocked = true;
                                            move.FromX = oldPosition;
                                            move.ToX = oldPosition;
                                            break;
                                        }
                                        if (IsTileOccupied(move.GameId, move.PlayerId, next))
                                            return BadRequest("Tile already occupied");

                                        currentPosition = next;
                                        // ✅ Har player ki apni carrot position
                                        int myCarrotPosition = GetCarrotPosition(player.PlayerOrder ?? 1);
                                        if (currentPosition == myCarrotPosition) player.HasEatenCarrot = true;
                                    }
                                    break;
                                }

                            case 2: // Turn right — no position change
                                direction = TurnRight(direction);
                                continue;

                            case 4: // Turn left — no position change
                                direction = TurnLeft(direction);
                                continue;
                        }
                    }

                    // ── Blocked: persist direction, advance turn, broadcast ──
                    if (blocked)
                    {
                        // ✅ Sirf direction update karo — position same rahegi
                        player.Direction = direction;
                        move.FromX = oldPosition;
                        move.ToX = oldPosition;  // ✅ ToX = OldPosition — blocked

                        await _db.SaveChangesAsync();
                        AdvanceTurn(move.GameId, move.PlayerId);
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        await Broadcast(game.RoomCode, "playerMoved", new
                        {
                            playerId = player.PlayerId,
                            newPosition = oldPosition,
                            direction = direction,
                            blocked = true
                        });
                        await BroadcastNextTurn(game.RoomCode, move.GameId);

                        return Ok(new
                        {
                            move.MoveId,
                            OldPosition = oldPosition,
                            NewPosition = oldPosition,
                            Direction = direction,
                            Message = "Blocked",
                            BlockedByHurdle = blocked,
                            BlockedByBoundary = (currentPosition < 0 || currentPosition > 80),
                            HasEatenCarrot = player.HasEatenCarrot,
                            GameStatus = game.GameStatus
                        });
                    }

                    // ── Win condition ─────────────────────────────────────────
                    //if (currentPosition == 40)
                    //{
                    //    if (player.HasEatenCarrot != true)
                    //    {
                    //        await tx.RollbackAsync();
                    //        return BadRequest("Eat your carrot before reaching destination");
                    //    }

                    //    int totalMoves = _db.GameMove.Count(m =>
                    //        m.GameId == move.GameId &&
                    //        m.PlayerId == move.PlayerId);

                    //    int finishPos = _db.Result.Count(r => r.GameId == move.GameId) + 1;

                    //    // ✅ Player ko finished mark karo
                    //    player.IsFinished = true;
                    //    player.FinishPosition = finishPos;
                    //    player.CurrentPosition = currentPosition;
                    //    player.Direction = direction;

                    //    _db.Result.Add(new Result
                    //    {
                    //        GameId = move.GameId,
                    //        PlayerId = player.PlayerId,
                    //        Position = finishPos,
                    //        Remarks = finishPos == 1 ? "Winner" : $"Finished #{finishPos}"
                    //    });

                    //    move.FromX = oldPosition;
                    //    move.ToX = currentPosition;

                    //    // ✅ Turn advance karo — game continue rahegi
                    //    AdvanceTurn(move.GameId, move.PlayerId);

                    //    // ✅ Check karo — sab players finish hue?
                    //    var allPlayers = _db.GamePlayers
                    //        .Where(p => p.GameId == move.GameId && p.IsActive == true)
                    //        .ToList();

                    //    bool allFinished = allPlayers.All(p => p.IsFinished);

                    //    if (allFinished)
                    //    {
                    //        // ✅ Sab finish — ab game complete karo
                    //        game.GameStatus = "Completed";

                    //        await _db.SaveChangesAsync();
                    //        await tx.CommitAsync();

                    //        // ✅ Results with positions
                    //        var finalResults = _db.Result
                    //            .Where(r => r.GameId == move.GameId)
                    //            .OrderBy(r => r.Position)
                    //            .Select(r => new
                    //            {
                    //                playerId = r.PlayerId,
                    //                position = r.Position,
                    //                remarks = r.Remarks,
                    //                totalMoves = _db.GameMove.Count(m =>
                    //                    m.GameId == move.GameId &&
                    //                    m.PlayerId == r.PlayerId)
                    //            })
                    //            .ToList();

                    //        await Broadcast(game.RoomCode, "gameCompleted", new
                    //        {
                    //            gameId = game.GameId,
                    //            results = finalResults
                    //        });

                    //        return Ok(new
                    //        {
                    //            GameStatus = "Completed",
                    //            TotalMoves = totalMoves,
                    //            FinishPosition = finishPos
                    //        });
                    //    }

                    //    // ✅ Sirf yeh player finish hua — game continue
                    //    await _db.SaveChangesAsync();
                    //    await tx.CommitAsync();

                    //    // ✅ Finished player ki starting position reset karo
                    //    // Woh apni initial position pe wapas jaye
                    //    int initialPosition = GetStartingPosition(player.PlayerOrder ?? 1);
                    //    player.CurrentPosition = initialPosition;
                    //    player.Direction = GetStartingDirection(player.PlayerOrder ?? 1);
                    //    await _db.SaveChangesAsync();

                    //    await Broadcast(game.RoomCode, "playerFinished", new
                    //    {
                    //        playerId = player.PlayerId,
                    //        finishPosition = finishPos,
                    //        totalMoves = totalMoves,
                    //        newPosition = initialPosition
                    //    });

                    //    await Broadcast(game.RoomCode, "playerMoved", new
                    //    {
                    //        playerId = player.PlayerId,
                    //        newPosition = initialPosition,
                    //        direction = GetStartingDirection(player.PlayerOrder ?? 1),
                    //        blocked = false
                    //    });

                    //    await BroadcastNextTurn(game.RoomCode, move.GameId);

                    //    return Ok(new
                    //    {
                    //        GameStatus = "PlayerFinished",
                    //        TotalMoves = totalMoves,
                    //        FinishPosition = finishPos,
                    //        NewPosition = initialPosition
                    //    });
                    //}
                    if (currentPosition == 40)
                    {
                        if (player.HasEatenCarrot != true)
                        {
                            await tx.RollbackAsync();
                            return BadRequest("Eat your carrot before reaching destination");
                        }

                        int totalMoves = _db.GameMove.Count(m =>
                            m.GameId == move.GameId &&
                            m.PlayerId == move.PlayerId);

                        int finishPos = _db.Result.Count(r => r.GameId == move.GameId) + 1;

                        // ✅ Player ko finished mark karo
                        player.IsFinished = true;
                        player.FinishPosition = finishPos;
                        player.CurrentPosition = currentPosition;
                        player.Direction = direction;

                        _db.Result.Add(new Result
                        {
                            GameId = move.GameId,
                            PlayerId = player.PlayerId,
                            Position = finishPos,
                            Remarks = finishPos == 1 ? "Winner" : $"Finished #{finishPos}"
                        });

                        move.FromX = oldPosition;
                        move.ToX = currentPosition;

                        // ✅ Turn advance karo — game continue rahegi
                        AdvanceTurn(move.GameId, move.PlayerId);

                        // ✅ Check karo — sab players finish hue?
                        var allPlayers = _db.GamePlayers
                            .Where(p => p.GameId == move.GameId && p.IsActive == true)
                            .ToList();

                        bool allFinished = allPlayers.All(p => p.IsFinished);

                        if (allFinished)
                        {
                            // ✅ Sab finish — ab game complete karo
                            game.GameStatus = "Completed";

                            await _db.SaveChangesAsync();
                            await tx.CommitAsync();

                            // ✅ Results with positions
                            var finalResults = _db.Result
                              .Where(r => r.GameId == move.GameId)
                              .OrderBy(r => r.Position)
                              .Select(r => new
                              {
                                  playerId = r.PlayerId,
                                  position = r.Position,
                                  remarks = r.Remarks,
                                  totalMoves = _db.GameMove.Count(m =>
                                      m.GameId == move.GameId &&
                                      m.PlayerId == r.PlayerId),
                                  // ✅ playerOrder aur playerName add karo
                                  playerOrder = _db.GamePlayers
                                      .Where(gp => gp.GameId == move.GameId && gp.PlayerId == r.PlayerId)
                                      .Select(gp => gp.PlayerOrder)
                                      .FirstOrDefault(),
                                  playerName = _db.Player
                                      .Where(p => p.PlayerId == r.PlayerId)
                                      .Select(p => p.PlayerName)
                                      .FirstOrDefault()
                              })
                              .ToList();
                            await Broadcast(game.RoomCode, "gameCompleted", new
                            {
                                gameId = game.GameId,
                                results = finalResults
                            });

                            return Ok(new
                            {
                                GameStatus = "Completed",
                                TotalMoves = totalMoves,
                                FinishPosition = finishPos
                            });
                        }

                        // ✅ Sirf yeh player finish hua — game continue
                        // Position reset transaction ke andar karo — ek hi commit
                        int initialPosition = GetStartingPosition(player.PlayerOrder ?? 1);
                        player.CurrentPosition = initialPosition;
                        player.Direction = GetStartingDirection(player.PlayerOrder ?? 1);

                        // ✅ Turn advance karo PEHLE save se
                        AdvanceTurn(move.GameId, move.PlayerId);

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync(); // ← sirf ek baar commit

                        await Broadcast(game.RoomCode, "playerFinished", new
                        {
                            playerId = player.PlayerId,
                            finishPosition = finishPos,
                            totalMoves = totalMoves,
                            newPosition = initialPosition
                        });

                        await Broadcast(game.RoomCode, "playerMoved", new
                        {
                            playerId = player.PlayerId,
                            newPosition = initialPosition,
                            direction = GetStartingDirection(player.PlayerOrder ?? 1),
                            blocked = false
                        });

                        await BroadcastNextTurn(game.RoomCode, move.GameId);

                        return Ok(new
                        {
                            GameStatus = "PlayerFinished",
                            TotalMoves = totalMoves,
                            FinishPosition = finishPos,
                            NewPosition = initialPosition
                        });
                    }

                    // ✅ Ab — pehle player update save karo phir AdvanceTurn
                    player.CurrentPosition = currentPosition;
                    player.Direction = direction;
                    move.FromX = oldPosition;
                    move.ToX = currentPosition;

                    await _db.SaveChangesAsync(); // ← player position save

                    AdvanceTurn(move.GameId, move.PlayerId); // ← advance (internally SaveChanges karta hai ab)

                    await tx.CommitAsync(); // ← sirf commit, no extra SaveChanges

                    await Broadcast(game.RoomCode, "playerMoved", new
                    {
                        playerId = player.PlayerId,
                        newPosition = currentPosition,
                        direction = direction,
                        blocked = false
                    });
                    await BroadcastNextTurn(game.RoomCode, move.GameId);

                    return Ok(new
                    {
                        move.MoveId,
                        OldPosition = oldPosition,
                        NewPosition = currentPosition,
                        Direction = direction,
                        HasEatenCarrot = player.HasEatenCarrot,
                        GameStatus = game.GameStatus
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(500, ex.InnerException?.InnerException?.Message ?? ex.Message);
                }
            }
        }*/

        // =====================================================================
        // UNDO LAST MOVE
        // =====================================================================
        [HttpPost("UndoLastMove")]
        public async Task<IActionResult> UndoLastMove(int gameId, int playerId)
        {
            using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    var lastMove = _db.GameMove
                        .Where(m => m.GameId == gameId && m.PlayerId == playerId)
                        .OrderByDescending(m => m.SequenceId)
                        .FirstOrDefault();

                    if (lastMove == null)
                        return BadRequest("No move to undo");

                    var player = _db.GamePlayers.FirstOrDefault(p =>
                        p.GameId == gameId && p.PlayerId == playerId);

                    if (player == null)
                        return NotFound("Player not found");

                    var game = _db.Game.FirstOrDefault(g => g.GameId == gameId);

                    if (game == null)
                        return NotFound("Game not found");

                    int previousPosition = lastMove.FromX ?? player.CurrentPosition ?? 64;

                    var usages = _db.PlayerCardUsage
                        .Where(u => u.MoveId == lastMove.MoveId)
                        .ToList();

                    foreach (var usage in usages)
                    {
                        var playerCard = _db.PlayerCard.FirstOrDefault(pc =>
                            pc.GameId == gameId &&
                            pc.PlayerId == playerId &&
                            pc.CardId == usage.CardId);

                        if (playerCard != null)
                        {
                            playerCard.Quantity += 1;
                        }
                    }

                    _db.PlayerCardUsage.RemoveRange(usages);

                    player.CurrentPosition = previousPosition;

                    var previousMove = _db.GameMove
                        .Where(m =>
                            m.GameId == gameId &&
                            m.PlayerId == playerId &&
                            m.MoveId != lastMove.MoveId)
                        .OrderByDescending(m => m.SequenceId)
                        .FirstOrDefault();

                    if (previousMove != null)
                    {
                        player.CurrentPosition = previousMove.ToX ?? previousPosition;
                    }

                    int myCarrotPosition = GetCarrotPosition(player.PlayerOrder ?? 1);

                    bool stillHasCarrot = _db.GameMove
                        .Where(m =>
                            m.GameId == gameId &&
                            m.PlayerId == playerId &&
                            m.MoveId != lastMove.MoveId)
                        .Any(m => m.ToX == myCarrotPosition);

                    player.HasEatenCarrot = stillHasCarrot;

                    _db.GameMove.Remove(lastMove);

                    RestoreTurnToPlayer(gameId, playerId);

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();

                    await Broadcast(game.RoomCode, "MoveUndone", new
                    {
                        playerId = playerId,
                        newPosition = player.CurrentPosition,
                        hasEatenCarrot = player.HasEatenCarrot
                    });

                    await BroadcastNextTurn(game.RoomCode, gameId);

                    return Ok(new
                    {
                        message = "Last dice move undone",
                        NewPosition = player.CurrentPosition,
                        HasEatenCarrot = player.HasEatenCarrot
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync();
                    return StatusCode(
                        500,
                        ex.InnerException?.InnerException?.Message ?? ex.Message
                    );
                }
            }
        }

        // =====================================================================
        // GET PLAYER POSITIONS
        // =====================================================================
        [HttpGet("GetPlayerPositions")]
        public IActionResult GetPlayerPositions(int gameId)
        {
            var players = _db.GamePlayers
                .Where(p => p.GameId == gameId && p.IsActive == true)
                .Select(p => new
                {
                    p.PlayerId,
                    p.CurrentPosition,
                    p.Direction,
                    p.PlayerOrder,
                    PlayerName = p.Player.PlayerName  // ✅ add karo
                })
                .ToList();

            return Ok(players);
        }

        // =====================================================================
        // GET DICE HISTORY BY PLAYER
        // =====================================================================
        [HttpGet("GetDiceByPlayer")]
        public IActionResult GetDiceByPlayer(int playerId, int gameId)
        {
            var list = _db.GameMove
                .Where(x => x.PlayerId == playerId && x.GameId == gameId)
                .OrderBy(x => x.SequenceId)
                .Select(x => new
                {
                    x.GameId,
                    x.SequenceId,
                    x.DiceValue
                })
                .ToList();

            return Ok(list);
        }

        // =====================================================================
        // PING
        // =====================================================================
        [HttpPost("Ping")]
        public IActionResult Ping([FromBody] string name)
        {
            return Ok(name);
        }

        // =====================================================================
        // GET GAME BY ROOM
        // =====================================================================
        [HttpGet("GetGameByRoom")]
        public IActionResult GetGameByRoom(string roomCode)
        {
            var game = _db.Game.FirstOrDefault(g => g.RoomCode == roomCode);

            if (game == null)
                return NotFound();

            return Ok(new
            {
                game.GameId,
                game.RoomCode,
                game.GameStatus
            });
        }

        // =====================================================================
        // GET PLAYERS
        // =====================================================================
        [HttpGet("GetPlayers")]
        public IActionResult GetPlayers(int gameId)
        {
            var players = _db.GamePlayers
                .Where(p => p.GameId == gameId && p.IsActive == true)
                .Select(p => new
                {
                    playerId = p.PlayerId,
                    name = "Player " + p.PlayerId, // temporary
                    currentPosition = p.CurrentPosition,
                    direction = p.Direction
                })
                .ToList();

            return Ok(players);
        }

        // =====================================================================
        // REQUEST MODEL
        // =====================================================================
        public class GameMoveRequest
        {
            public int GameId { get; set; }
            public int PlayerId { get; set; }
        }

        // =====================================================================
        // PRIVATE HELPERS
        // =====================================================================

        private string GenerateRoomCode()
        {
            const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            lock (_rndLock)
            {
                char first = letters[_rnd.Next(letters.Length)];
                char second = letters[_rnd.Next(letters.Length)];
                int nums = _rnd.Next(1000, 10000);
                return $"{first}{second}{nums}";
            }
        }

        private int GetNextSequenceId(int gameId, int playerId)
        {
            var last = _db.GameMove
                .Where(m => m.GameId == gameId && m.PlayerId == playerId)
                .OrderByDescending(m => m.SequenceId)
                .Select(m => (int?)m.SequenceId)
                .FirstOrDefault();

            return (last ?? 0) + 1;
        }

        /// <summary>
        /// Pushes the current player to the back of the turn queue and
        /// renumbers all turns 1..N to prevent unbounded growth.
        /// </summary>
        private void AdvanceTurn(int gameId, int currentPlayerId)
        {
            var turns = _db.GameTurn
                .Where(t => t.GameId == gameId)
                .OrderBy(t => t.TurnNumber)
                .ToList();

            if (turns.Count == 0) return;

            var currentEntry = turns.FirstOrDefault(t => t.CurrentPlayerId == currentPlayerId);
            if (currentEntry == null) return;

            var currentPlayer = _db.GamePlayers
                .FirstOrDefault(p => p.GameId == gameId && p.PlayerId == currentPlayerId);

            if (currentPlayer != null && currentPlayer.IsFinished)
            {
                _db.GameTurn.Remove(currentEntry);
            }
            else
            {
                // ✅ Remove current entry, re-add at end
                _db.GameTurn.Remove(currentEntry);
                _db.SaveChanges(); // ← Pehle remove save karo

                var remaining = _db.GameTurn
                    .Where(t => t.GameId == gameId)
                    .OrderBy(t => t.TurnNumber)
                    .ToList();

                int n = 1;
                foreach (var t in remaining) t.TurnNumber = n++;

                // ✅ Current player ko end mein add karo
                _db.GameTurn.Add(new GameTurn
                {
                    GameId = gameId,
                    CurrentPlayerId = currentPlayerId,
                    TurnNumber = remaining.Count + 1
                });
            }

            // ✅ Final renumber
            _db.SaveChanges();
            var final = _db.GameTurn
                .Where(t => t.GameId == gameId)
                .OrderBy(t => t.TurnNumber)
                .ToList();

            int i = 1;
            foreach (var t in final) t.TurnNumber = i++;
        }

        /// Moves a player's turn entry to the front of the queue (used by Undo).
        /// </summary>
        private void RestoreTurnToPlayer(int gameId, int playerId)
        {
            var turns = _db.GameTurn
                .Where(t => t.GameId == gameId)
                .OrderBy(t => t.TurnNumber)
                .ToList();

            if (turns.Count == 0) return;

            var entry = turns.FirstOrDefault(t => t.CurrentPlayerId == playerId);
            if (entry == null) return;

            entry.TurnNumber = turns.Min(t => t.TurnNumber) - 1;

            // Renumber 1..N
            var reordered = _db.GameTurn
                .Where(t => t.GameId == gameId)
                .OrderBy(t => t.TurnNumber)
                .ToList();

            int n = 1;
            foreach (var t in reordered) t.TurnNumber = n++;
        }

        /// <summary>
        /// Broadcasts turnChanged with the next player's ID.
        /// Must be called AFTER SaveChanges so DB reflects updated order.
        /// </summary>
        private async Task BroadcastNextTurn(string? roomCode, int gameId)
        {
            if (string.IsNullOrWhiteSpace(roomCode))
                return;

            // ✅ AsNoTracking — fresh data lo cache se nahi
            var next = _db.GameTurn
                .AsNoTracking()
                .Where(t => t.GameId == gameId)
                .OrderBy(t => t.TurnNumber)
                .FirstOrDefault();

            if (next != null)
            {
                // ✅ AsNoTracking — fresh player data
                var nextPlayer = _db.GamePlayers
                    .AsNoTracking()
                    .FirstOrDefault(p => p.GameId == gameId && p.PlayerId == next.CurrentPlayerId);

                await Broadcast(roomCode, "turnChanged", new
                {
                    currentPlayerId = next.CurrentPlayerId,
                    currentPlayerOrder = nextPlayer?.PlayerOrder ?? 1
                });
            }
        }

        /// <summary>
        /// Returns true when the board tile at the given flat index is a
        /// blocking asset (Puddle or Fence).
        /// </summary>
        private bool IsBoardBlocked(int gameId, int positionIndex)
        {
            // ✅ Hardcoded hurdle positions — board pe fixed locations
            var hurdlePositions = new HashSet<int>
            {
                1, 2, 3, 4, 5, 6, 7, 9, 17, 18, 26, 27,
                30, 32, 35, 36, 44, 45, 48, 50, 53, 54,
                62, 63, 71, 73, 74, 75, 76, 77, 78, 79
            };

            return hurdlePositions.Contains(positionIndex);
        }
        /// <summary>
        /// Returns true when another active player already occupies the tile.
        /// </summary>
        private bool IsTileOccupied(int gameId, int movingPlayerId, int positionIndex)
        {
            return _db.GamePlayers.Any(p =>
                p.GameId == gameId &&
                p.PlayerId != movingPlayerId &&
                p.CurrentPosition == positionIndex &&
                p.IsActive == true);
        }

        private int MoveOneStep(int pos, string direction)
        {
            switch (direction)
            {
                case "up": return pos - 9;
                case "down": return pos + 9;
                case "left": return pos - 1;
                case "right": return pos + 1;
                default: return pos;
            }
        }

        private string TurnRight(string direction)
        {
            switch (direction)
            {
                case "up": return "right";
                case "right": return "down";
                case "down": return "left";
                case "left": return "up";
                default: return direction;
            }
        }

        private string TurnLeft(string direction)
        {
            switch (direction)
            {
                case "up": return "left";
                case "left": return "down";
                case "down": return "right";
                case "right": return "up";
                default: return direction;
            }
        }
    }
}