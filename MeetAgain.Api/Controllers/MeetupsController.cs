using Google.Cloud.Firestore;
using MeetAgain.Server.Models;
using MeetAgain.Server.Services;
using MeetAgain.Shared.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace MeetAgain.Api.Controllers;

[ApiController]
[Route("api/meetups")]
public class MeetupsController : ControllerBase
{
    private readonly MeetupService _svc;
    private readonly FirestoreService _fs;
    private readonly FirestoreDb _db;

    public MeetupsController(MeetupService svc, FirestoreService fs, FirestoreDb db)
    {
        _svc = svc;
        _fs = fs;
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetMine() => Ok(await _svc.GetMyMeetupsAsync());

    // Allowed RSVP values (the UI only sends these three).
    private static readonly HashSet<string> AllowedRsvpStatuses = new() { "accepted", "declined", "maybe" };

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateMeetupRequest req)
    {
        // Invitees must be the caller's friends (users/{uid}/friends/{friendId}).
        var invited = req.InvitedFriendIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (invited is { Count: > 0 })
        {
            var friendsRef = _db.Collection("users").Document(User.GetUid()).Collection("friends");
            foreach (var friendId in invited)
            {
                var friendDoc = await friendsRef.Document(friendId).GetSnapshotAsync();
                if (!friendDoc.Exists)
                    return BadRequest(new { error = "Invitees must be your friends.", userId = friendId });
            }
        }

        return Ok(await _svc.CreateMeetupAsync(req.Model, invited));
    }

    [HttpGet("{id}/detail")]
    public async Task<IActionResult> Detail(string id)
    {
        var detail = await _svc.GetMeetupDetailAsync(id);
        if (detail == null) return NotFound();
        return Ok(detail);
    }

    // The raw meetup record (used by the edit page). Only the creator or an invited person may read it.
    [HttpGet("{id}")]
    public async Task<IActionResult> GetRecord(string id)
    {
        var meetup = await _fs.GetMeetupByIdAsync(id);
        if (meetup == null) return NotFound();

        var uid = User.GetUid();
        if (meetup.CreatorUserId != uid)
        {
            var participant = await _db.Collection("meetups").Document(id)
                .Collection("participants").Document(uid).GetSnapshotAsync();
            if (!participant.Exists)
                return StatusCode(StatusCodes.Status403Forbidden);
        }
        return Ok(meetup);
    }

    [HttpPost("{id}/respond")]
    public async Task<IActionResult> Respond(string id, [FromBody] RespondRequest req)
    {
        var status = req.Status?.Trim().ToLowerInvariant() ?? "";
        if (!AllowedRsvpStatuses.Contains(status))
            return BadRequest(new { error = "Status must be accepted, declined or maybe." });

        return Ok(await _svc.RespondToMeetupAsync(id, status));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] Meetup meetup)
    {
        meetup.Id = id;
        return Ok(await _svc.UpdateMeetupAsync(meetup));
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id) => Ok(await _svc.DeleteMeetupAsync(id));
}
