// Phase 8.4: chat between customers and providers, run through the real handler with in-memory stand-ins.
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Chat;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Common;
using CamCare.Domain.Messaging;

internal static class ChatChecks
{
    public static void Run(Action<string, Func<bool>> check, MemMarket m, MarketClock clock,
        Guid customer, Guid stranger, Guid provider, Guid unverifiedProvider, Guid paidBooking, Guid endedBooking)
    {
        var ct = CancellationToken.None;
        var chats = new MemChats(m);
        var pushed = new FakeChatNotifier();
        ICurrentUser Customer(Guid id) => new TestUser(id, [Roles.Customer], [AuthMethods.Otp]);
        ICurrentUser Provider(Guid id) => new TestUser(id, [Roles.Provider], [AuthMethods.Otp]);
        ChatHandler Chat(ICurrentUser u) => new(u, chats, m, m, pushed, m, clock);

        // ---- Domain ----
        var sample = Conversation.Enquiry(customer, provider, clock.UtcNow);
        check("a message is trimmed", () => sample.Write(customer, "  Hello  ", clock.UtcNow).Body == "Hello");
        check("an empty message is refused", () => Throws(() => sample.Write(customer, "   ", clock.UtcNow), "chat.body"));
        check("a message over 2000 characters is refused", () => Throws(() => sample.Write(customer, new string('a', 2001), clock.UtcNow), "chat.body"));
        check("someone outside the chat cannot write in it", () => Throws(() => sample.Write(stranger, "Hi", clock.UtcNow), "chat.not_participant"));
        check("the sender's own message is never marked read by them", () => !sample.Write(customer, "Hi", clock.UtcNow).MarkReadBy(customer, clock.UtcNow));

        // ---- Booking chat ----
        var opened = Chat(Customer(customer)).OpenForBookingAsync(paidBooking, ct).Result.Value!;
        check("the customer opens the booking chat", () => opened.BookingId == paidBooking && opened.CustomerId == customer && opened.ProviderId == provider && opened.CanWrite);
        check("the provider opening it gets the same chat, not a second one", () =>
            Chat(Provider(provider)).OpenForBookingAsync(paidBooking, ct).Result.Value!.Id == opened.Id && chats.Conversations.Count == 1);
        check("a stranger cannot open someone else's booking chat (404)", () =>
            Chat(Customer(stranger)).OpenForBookingAsync(paidBooking, ct).Result.Failure?.Kind == ErrorKind.NotFound);

        var hello = Chat(Customer(customer)).SendAsync(opened.Id, "Hello, is 9:00 still fine?", ct).Result.Value!;
        check("the customer sends a message", () => hello.SenderId == customer && hello.Kind == MessageKind.Text && hello.ReadAt is null);
        check("it is pushed live to both people's apps", () =>
            pushed.Messages.Count == 1 && pushed.Messages[0].Users.Order().SequenceEqual(new[] { customer, provider }.Order()));
        check("a stranger cannot write in the chat (404)", () =>
            Chat(Customer(stranger)).SendAsync(opened.Id, "Hi", ct).Result.Failure?.Kind == ErrorKind.NotFound);
        check("a stranger cannot read the chat (404)", () =>
            Chat(Customer(stranger)).GetMessagesAsync(opened.Id, null, 30, ct).Result.Failure?.Kind == ErrorKind.NotFound);

        check("the provider's chat list shows one unread message with the customer's name", () =>
        {
            var row = Chat(Provider(provider)).ListAsync(1, 20, ct).Result.Value!.Items.Single();
            return row.Unread == 1 && row.LastMessage == "Hello, is 9:00 still fine?" && row.BookingCode == m.Bookings.Single(b => b.Id == paidBooking).Code;
        });
        check("the sender has nothing unread", () => Chat(Customer(customer)).ListAsync(1, 20, ct).Result.Value!.Items.Single().Unread == 0);

        clock.Advance(TimeSpan.FromMinutes(1));
        var receipt = Chat(Provider(provider)).MarkReadAsync(opened.Id, ct).Result.Value!;
        check("the provider reads it: one message marked, read receipt pushed to the customer only", () =>
            receipt.MessageIds.SequenceEqual([hello.Id]) && pushed.Receipts.Count == 1 && pushed.Receipts[0].User == customer);
        check("reading again changes nothing and pushes nothing", () =>
            Chat(Provider(provider)).MarkReadAsync(opened.Id, ct).Result.Value!.MessageIds.Count == 0 && pushed.Receipts.Count == 1);
        check("the provider now has nothing unread", () => Chat(Provider(provider)).ListAsync(1, 20, ct).Result.Value!.Items.Single().Unread == 0);

        var reply = Chat(Provider(provider)).SendAsync(opened.Id, "Yes, see you at 9:00.", ct).Result.Value!;
        check("messages come newest first", () =>
        {
            var list = Chat(Customer(customer)).GetMessagesAsync(opened.Id, null, 30, ct).Result.Value!;
            return list.Count == 2 && list[0].Id == reply.Id && list[1].Id == hello.Id && list[1].ReadAt is not null;
        });
        check("older messages are fetched with 'before'", () =>
            Chat(Customer(customer)).GetMessagesAsync(opened.Id, reply.SentAt, 30, ct).Result.Value!.Single().Id == hello.Id);
        check("asking for more than 100 messages at once is refused", () =>
            Chat(Customer(customer)).GetMessagesAsync(opened.Id, null, 101, ct).Result.Failure?.Kind == ErrorKind.Validation);

        // ---- A booking that ended without a job ----
        var ended = Chat(Customer(customer)).OpenForBookingAsync(endedBooking, ct).Result.Value!;
        check("the chat of an expired booking can be read but not written", () =>
            !ended.CanWrite && Chat(Customer(customer)).SendAsync(ended.Id, "Hello?", ct).Result.Failure?.Code == "chat.closed");

        // ---- Enquiry before booking ----
        check("a provider cannot start an enquiry", () =>
            Chat(Provider(provider)).OpenEnquiryAsync(provider, ct).Result.Failure?.Code == "chat.customer_only");
        check("an enquiry to an unverified provider is refused (404)", () =>
            Chat(Customer(customer)).OpenEnquiryAsync(unverifiedProvider, ct).Result.Failure?.Kind == ErrorKind.NotFound);
        var enquiry = Chat(Customer(customer)).OpenEnquiryAsync(provider, ct).Result.Value!;
        check("a customer opens an enquiry with a verified provider", () => enquiry.BookingId is null && enquiry.CanWrite && enquiry.Id != opened.Id);
        check("opening it again gives the same enquiry", () => Chat(Customer(customer)).OpenEnquiryAsync(provider, ct).Result.Value!.Id == enquiry.Id);
        clock.Advance(TimeSpan.FromMinutes(1));
        Chat(Customer(customer)).SendAsync(enquiry.Id, "Do you also clean windows?", ct).Wait();
        check("the customer's list has the enquiry first (newest activity), then the booking chats", () =>
        {
            var page = Chat(Customer(customer)).ListAsync(1, 20, ct).Result.Value!;
            return page.Total == 3 && page.Items[0].Id == enquiry.Id && page.Items[0].OtherPartyName == "Sokha Cool Air";
        });
    }

    private static bool Throws(Action action, string code)
    {
        try { action(); return false; }
        catch (DomainException ex) { return ex.Code == code; }
    }
}

internal sealed class FakeChatNotifier : IChatNotifier
{
    public List<(Guid[] Users, object Message)> Messages { get; } = [];

    public List<(Guid User, object Receipt)> Receipts { get; } = [];

    public Task MessageSentAsync(IReadOnlyCollection<Guid> userIds, object message, CancellationToken cancellationToken)
    {
        Messages.Add((userIds.ToArray(), message));
        return Task.CompletedTask;
    }

    public Task MessagesReadAsync(Guid userId, object receipt, CancellationToken cancellationToken)
    {
        Receipts.Add((userId, receipt));
        return Task.CompletedTask;
    }
}

/// <summary>In-memory chats, with the database's uniqueness and participant rules.</summary>
internal sealed class MemChats(MemMarket market) : IChatRepository
{
    public List<Conversation> Conversations { get; } = [];

    public List<Message> Messages { get; } = [];

    public Task<Conversation?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Conversations.FirstOrDefault(c => c.Id == id));

    public Task<Conversation?> FindForBookingAsync(Guid bookingId, CancellationToken cancellationToken) =>
        Task.FromResult(Conversations.FirstOrDefault(c => c.BookingId == bookingId));

    public Task<Conversation?> FindEnquiryAsync(Guid customerId, Guid providerId, CancellationToken cancellationToken) =>
        Task.FromResult(Conversations.FirstOrDefault(c => c.BookingId == null && c.CustomerId == customerId && c.ProviderId == providerId));

    public Task AddAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        // Like the unique booking_id column and the one-enquiry-per-pair index.
        if (Conversations.Any(c => (conversation.BookingId is not null && c.BookingId == conversation.BookingId)
            || (conversation.BookingId is null && c.BookingId is null && c.CustomerId == conversation.CustomerId && c.ProviderId == conversation.ProviderId)))
        {
            throw new DataConflictException("data.duplicate", "That record already exists.");
        }

        Conversations.Add(conversation);
        return Task.CompletedTask;
    }

    public Task AddMessageAsync(Message message, CancellationToken cancellationToken)
    {
        // Like the messages_participants trigger.
        var conversation = Conversations.Single(c => c.Id == message.ConversationId);
        if (!conversation.IsParticipant(message.SenderId))
        {
            throw new DomainException("data.rule", "sender is not a participant (database rule, emulated)");
        }

        Messages.Add(message);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Message>> ListMessagesAsync(Guid conversationId, DateTimeOffset? before, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Message>>(Messages
            .Where(x => x.ConversationId == conversationId && (before == null || x.SentAt < before))
            .OrderByDescending(x => x.SentAt).ThenByDescending(x => x.Id).Take(limit).ToList());

    public Task<IReadOnlyList<Message>> ListUnreadAsync(Guid conversationId, Guid readerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Message>>(Messages.Where(x => x.ConversationId == conversationId && x.SenderId != readerId && x.ReadAt == null).ToList());

    public Task<(IReadOnlyList<ConversationSummary> Items, int Total)> ListSummariesAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var mine = Conversations.Where(c => c.CustomerId == userId || c.ProviderId == userId).ToList();
        var rows = mine.Select(c =>
        {
            var last = Messages.Where(x => x.ConversationId == c.Id).OrderByDescending(x => x.SentAt).FirstOrDefault();
            var other = c.CustomerId == userId
                ? market.Providers.All.FirstOrDefault(p => p.Id == c.ProviderId)?.BusinessName
                : "Customer";
            return new ConversationSummary(c.Id, c.BookingId, market.Bookings.FirstOrDefault(b => b.Id == c.BookingId)?.Code,
                c.CustomerId, c.ProviderId, other ?? "CamCare user", last?.Body, last?.SentAt,
                Messages.Count(x => x.ConversationId == c.Id && x.SenderId != userId && x.ReadAt == null), c.CreatedAt);
        })
        .OrderByDescending(r => r.LastMessageAt ?? r.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult<(IReadOnlyList<ConversationSummary>, int)>((rows, mine.Count));
    }
}
