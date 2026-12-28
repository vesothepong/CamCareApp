using CamCare.Application.Abstractions;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;
using CamCare.Domain.Quotations;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Chat;

/// <summary>
/// Turns stored messages into what the apps see: fresh photo links, and the cards of price requests and prices as they
/// are now. Both people get the same view, so nothing here may show the address.
/// </summary>
public sealed class MessageViewBuilder(
    IAttachmentRepository attachments,
    IFileStorage storage,
    IQuotationRepository quotations,
    IBookingRepository bookings,
    ICatalogRepository catalog,
    IScheduleRepository schedule,
    IExtraWorkRepository extras)
{
    public static readonly TimeSpan PhotoLinkLifetime = TimeSpan.FromMinutes(15);

    public async Task<IReadOnlyList<MessageView>> BuildAsync(IReadOnlyList<Message> messages, CancellationToken cancellationToken)
    {
        var attachmentIds = messages.Where(m => m.AttachmentId is not null).Select(m => m.AttachmentId!.Value).Distinct().ToList();
        var keys = attachmentIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await attachments.FindManyAsync(attachmentIds, cancellationToken)).ToDictionary(a => a.Id, a => a.FileKey);

        var versionIds = messages.Where(m => m.QuotationVersionId is not null).Select(m => m.QuotationVersionId!.Value).Distinct().ToList();
        var versions = versionIds.Count == 0
            ? new Dictionary<Guid, QuotationVersion>()
            : (await quotations.FindVersionsAsync(versionIds, cancellationToken)).ToDictionary(v => v.Id);

        // A price that waits for an answer is compared with the one it replaced, which may be on an earlier page.
        var replacedIds = versions.Values.Where(v => v is { Status: QuotationStatus.Pending, SupersedesId: { } old } && !versions.ContainsKey(old)).Select(v => v.SupersedesId!.Value).ToList();
        if (replacedIds.Count > 0)
        {
            foreach (var replaced in await quotations.FindVersionsAsync(replacedIds, cancellationToken))
            {
                versions[replaced.Id] = replaced;
            }
        }

        var bookingOfVersion = versionIds.Count == 0
            ? new Dictionary<Guid, Guid>()
            : await quotations.FindVersionBookingsAsync(versionIds, cancellationToken);

        var requestIds = messages.Where(IsRequestCard).Select(m => m.BookingId!.Value).ToList();
        var extraIds = messages.Where(m => m.ExtraWorkId is not null).Select(m => m.ExtraWorkId!.Value).Distinct().ToList();
        var extraWork = extraIds.Count == 0
            ? new Dictionary<Guid, ExtraWork>()
            : (await extras.FindManyAsync(extraIds, cancellationToken)).ToDictionary(e => e.Id);
        var bookingIds = requestIds.Concat(bookingOfVersion.Values).Concat(extraWork.Values.Select(e => e.BookingId)).Distinct().ToList();
        var found = bookingIds.Count == 0
            ? new Dictionary<Guid, Booking>()
            : (await bookings.FindManyAsync(bookingIds, cancellationToken)).ToDictionary(b => b.Id);

        var requests = new Dictionary<Guid, RequestCard>();
        foreach (var booking in requestIds.Distinct().Where(found.ContainsKey).Select(id => found[id]))
        {
            requests[booking.Id] = await RequestAsync(booking, cancellationToken);
        }

        return messages.Select(m => new MessageView(
            m.Id, m.ConversationId, m.SenderId, m.Kind, m.Body,
            m.AttachmentId is { } a && keys.TryGetValue(a, out var key) ? storage.GetReadUrl(key, PhotoLinkLifetime).ToString() : null,
            m.QuotationVersionId is { } v && versions.TryGetValue(v, out var version)
                ? Price(version, version.SupersedesId is { } old ? versions.GetValueOrDefault(old) : null, bookingOfVersion.TryGetValue(version.Id, out var bookingId) ? found.GetValueOrDefault(bookingId) : null)
                : null,
            m.SentAt, m.ReadAt)
        {
            BookingId = m.BookingId,
            Request = IsRequestCard(m) ? requests.GetValueOrDefault(m.BookingId!.Value) : null,
            Extra = m.ExtraWorkId is { } e && extraWork.TryGetValue(e, out var extra) ? ExtraWorkView.From(extra, found.GetValueOrDefault(extra.BookingId)) : null,
        }).ToList();
    }

    private static bool IsRequestCard(Message m) => m is { Kind: MessageKind.System, BookingId: not null };

    private static QuotationCard Price(QuotationVersion version, QuotationVersion? previous, Booking? booking)
    {
        var change = TimeChange.For(version, previous, booking?.ScheduledStart);
        return new QuotationCard(version.Id, booking?.Id, version.VersionNo, version.TotalAmount, version.Currency, version.Status, version.ValidUntil)
        {
            Lines = QuotationLineView.ListFor(version),
            Note = version.Note,
            JobStart = version.ProposedStart,
            JobEnd = version.ProposedEnd,
            BookingStatus = booking?.Status,
            PreviousStart = change?.From,
            SamePrice = change?.SamePrice ?? false,
        };
    }

    private async Task<RequestCard> RequestAsync(Booking booking, CancellationToken cancellationToken)
    {
        var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken);
        return new RequestCard(
            booking.Id, booking.Code, booking.Status, service?.TitleEn, service?.TitleKm, booking.ProblemDescription, booking.AddressDistrict,
            JobDistance.Km(await schedule.FindWorkAreaAsync(booking.ProviderId, cancellationToken), booking),
            booking.ScheduledStart, booking.ScheduledEnd, booking.RespondBy)
        {
            AskedProviders = booking.RequestGroupId is { } groupId ? (await bookings.ListGroupAsync(groupId, cancellationToken)).Count : 1,
            ChoseAnother = ChosenProviders.ClosedBy(booking),
        };
    }
}

/// <summary>How far a job is from the provider's base, in whole kilometres; null without a base or a pin.</summary>
public static class JobDistance
{
    public static int? Km(WorkArea? area, Booking booking) =>
        area is not null && booking is { Latitude: { } latitude, Longitude: { } longitude }
            ? Coverage.RoundedKm(area.Base.DistanceKmTo(new MapPin(latitude, longitude)))
            : null;
}

/// <summary>Adds what only the booking page needs: the photos of a price request, and the distance for the provider.</summary>
public sealed class BookingExtras(
    ICurrentUser user,
    IBookingRepository bookings,
    IChatRepository chats,
    IAttachmentRepository attachments,
    IFileStorage storage,
    IScheduleRepository schedule)
{
    public async Task<BookingView> ApplyAsync(BookingView view, CancellationToken cancellationToken)
    {
        if (view.BookingType != BookingType.QuoteBased || await bookings.FindAsync(view.Id, cancellationToken) is not { } booking || user.UserId is not { } viewer || !booking.IsParticipant(viewer))
        {
            return view;
        }

        var ids = await chats.ListBookingPhotosAsync(view.Id, cancellationToken);
        var files = ids.Count == 0 ? [] : await attachments.FindManyAsync(ids, cancellationToken);
        return view with
        {
            Photos = files.OrderBy(a => a.CreatedAt).Select(a => storage.GetReadUrl(a.FileKey, MessageViewBuilder.PhotoLinkLifetime).ToString()).ToList(),
            DistanceKm = viewer == booking.ProviderId ? JobDistance.Km(await schedule.FindWorkAreaAsync(booking.ProviderId, cancellationToken), booking) : null,
        };
    }
}

/// <summary>
/// Posts request cards, price cards and decision notes into the chat of a booking's two people, as part of the same save as the quotation itself,
/// so a quotation and its card are stored together or not at all. After the save, <see cref="PublishAsync"/> pushes them live.
/// </summary>
public sealed class BookingChatPoster(IChatRepository chats, IChatNotifier notifier, MessageViewBuilder views)
{
    private readonly List<(Conversation Conversation, Message Message)> _staged = [];

    public async Task RequestCardAsync(Booking booking, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var conversation = await ConversationAsync(booking, now, cancellationToken);
        Stage(conversation, conversation.WriteRequestCard(booking.CustomerId, booking.Id, booking.ProblemDescription ?? string.Empty, now));
        await chats.AddMessageAsync(_staged[^1].Message, cancellationToken);
    }

    public async Task CardAsync(Booking booking, QuotationVersion version, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var conversation = await ConversationAsync(booking, now, cancellationToken);
        Stage(conversation, conversation.WriteQuotationCard(booking.ProviderId, version.Id, version.VersionNo, version.TotalAmount, version.Currency, now));
        await chats.AddMessageAsync(_staged[^1].Message, cancellationToken);
    }

    public async Task ExtraCardAsync(Booking booking, ExtraWork extra, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var conversation = await ConversationAsync(booking, now, cancellationToken);
        Stage(conversation, conversation.WriteExtraCard(booking.ProviderId, extra.Id, extra.Description, extra.Amount, extra.Currency, now));
        await chats.AddMessageAsync(_staged[^1].Message, cancellationToken);
    }

    public async Task NoteAsync(Booking booking, Guid actorId, string text, Guid? versionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var conversation = await ConversationAsync(booking, now, cancellationToken);
        Stage(conversation, conversation.WriteNote(actorId, text, versionId, now));
        await chats.AddMessageAsync(_staged[^1].Message, cancellationToken);
    }

    /// <summary>Pushes the posted messages to both people's open apps. Call after the save succeeded.</summary>
    public async Task PublishAsync(CancellationToken cancellationToken)
    {
        if (_staged.Count == 0)
        {
            return;
        }

        var built = await views.BuildAsync(_staged.Select(s => s.Message).ToList(), cancellationToken);
        for (var i = 0; i < built.Count; i++)
        {
            var c = _staged[i].Conversation;
            await notifier.MessageSentAsync([c.CustomerId, c.ProviderId], built[i], cancellationToken);
        }

        _staged.Clear();
    }

    private void Stage(Conversation conversation, Message message) => _staged.Add((conversation, message));

    private async Task<Conversation> ConversationAsync(Booking booking, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_staged.FirstOrDefault(s => s.Conversation.CustomerId == booking.CustomerId && s.Conversation.ProviderId == booking.ProviderId).Conversation is { } staged)
        {
            return staged;
        }

        var conversation = await chats.FindBetweenAsync(booking.CustomerId, booking.ProviderId, cancellationToken);
        if (conversation is null)
        {
            conversation = Conversation.Between(booking.CustomerId, booking.ProviderId, now);
            await chats.AddAsync(conversation, cancellationToken);
        }

        return conversation;
    }
}
