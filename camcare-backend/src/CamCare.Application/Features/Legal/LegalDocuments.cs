namespace CamCare.Application.Features.Legal;

public sealed record LegalSection(string Heading, string Body);

/// <summary>A policy page. <see cref="LegalSection.Body"/> holds paragraphs separated by a blank line; a line starting with "• " is a list item.</summary>
public sealed record LegalDocument(string Kind, string Language, string Title, DateOnly Updated, IReadOnlyList<LegalSection> Sections);

/// <summary>
/// The privacy policy and the terms of use, in English and Khmer, served to the app and the website from one place so they
/// never disagree. Written in plain words. They are a starting point: a lawyer in Cambodia should review them before CamCare
/// takes real payments.
/// </summary>
public static class LegalDocuments
{
    public static readonly DateOnly Updated = new(2026, 12, 30);

    public static LegalDocument? Find(string kind, string? language)
    {
        var km = string.Equals(language, "km", StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            "privacy" => km ? PrivacyKm : PrivacyEn,
            "terms" => km ? TermsKm : TermsEn,
            _ => null,
        };
    }

    private static readonly LegalDocument PrivacyEn = new("privacy", "en", "Privacy policy", Updated,
    [
        new("Who we are", "CamCare is an app and website that connects people in Phnom Penh with providers of home services: air-conditioner repair, plumbing, electrical work and cleaning. This policy explains what we collect, why, who sees it and what you can do about it."),
        new("What we collect", """
            • Your account: your name, email, phone number and language. Your password is stored only as a secure hash, never as text.
            • Your bookings: the service, the date, the address of the job and its place on the map if you set one, what you wrote about the problem, prices, and the messages and photos you send in the chat.
            • Payments: amounts, status and references. Card and bank details are handled by the payment service (KHQR through your bank); CamCare does not see your card number.
            • Refunds: when we owe you one, the bank or wallet account you tell us to send it to (stored encrypted, kept for your next refund).
            • Providers only: business details, the ID and certificate or reference you send to be verified, your photos, the base you work from (kept to about 100 metres) and how far you travel, and the bank or wallet account we pay you to (stored encrypted).
            • Reviews and reports you write.
            • Security records: when you sign in and from which network, kept to protect your account.
            """),
        new("Why we use it", """
            • To make bookings work: so the provider knows where to go and how to reach you, and you know who is coming.
            • To take payments, hold them safely until the job is done, pay providers and send refunds.
            • To check providers before they can take bookings.
            • To keep people safe: to look at reports and problems, and to stop misuse.
            • To send you alerts in the app and, if you turn it on, on Telegram.
            • To follow the law, for example to keep payment records.
            We do not sell your information, and we do not use it for advertising.
            """),
        new("Who sees what", """
            • A provider sees your name, phone number and the job address only for bookings with them, and the exact address and map place only after you have paid.
            • Customers see a provider's business name, photos, services and reviews, and about how far away they are, never the base itself.
            • Reviews show a short name, such as "Srey P.".
            • CamCare staff see what they need for support, safety and payments. Every sensitive action they take is recorded.
            • Services that run CamCare for us: hosting, photo storage, email and Telegram for alerts. Alerts never contain your address, your phone number or your chat messages.
            """),
        new("Photos", "When you send a photo in the chat, or a provider adds a photo to their page, CamCare removes the hidden location data from it before it is stored."),
        new("How long we keep it", "We keep your information while your account is open. When you delete your account, we remove your name, email, phone number, password, saved addresses, refund account, alerts, Telegram link and, for providers, photos, documents, work area and payout account. The address and its place on the map are removed from your past bookings too. We keep the bookings, payments and reviews themselves, without your name, because the law and the other person need them; they show \"Deleted user\" or \"Former customer\"."),
        new("Your choices", """
            • Change your name, phone number and language in your profile.
            • Turn Telegram alerts on or off at any time.
            • Delete your account in the app (Profile) or on the website (Settings).
            • Ask our support for a copy of the information we hold about you.
            """),
        new("Security", "Passwords are hashed, sessions expire and can be ended, staff accounts need a second sign-in step, and payout and refund account numbers are encrypted. No system is perfect: if you think someone else used your account, change your password and tell us."),
        new("Children", "CamCare is for people aged 18 and over."),
        new("Changes", "If we change this policy in a way that matters, we will tell you in the app before it applies. The date at the top shows the latest version."),
        new("Contact", "Questions about your information go to CamCare support. You find the Telegram account and email under Help."),
    ]);

    private static readonly LegalDocument PrivacyKm = new("privacy", "km", "គោលការណ៍ឯកជនភាព", Updated,
    [
        new("យើងជានរណា", "CamCare គឺជាកម្មវិធី និងគេហទំព័រដែលភ្ជាប់ប្រជាជននៅភ្នំពេញជាមួយអ្នកផ្តល់សេវាតាមផ្ទះ៖ ជួសជុលម៉ាស៊ីនត្រជាក់ ទុយោទឹក អគ្គិសនី និងការសម្អាត។ គោលការណ៍នេះពន្យល់ថាយើងប្រមូលអ្វី ហេតុអ្វី អ្នកណាឃើញ និងអ្វីដែលអ្នកអាចធ្វើបាន។"),
        new("អ្វីដែលយើងប្រមូល", """
            • គណនីរបស់អ្នក៖ ឈ្មោះ អ៊ីមែល លេខទូរស័ព្ទ និងភាសា។ ពាក្យសម្ងាត់ត្រូវបានរក្សាទុកតែជាទម្រង់ hash ដែលមានសុវត្ថិភាព មិនមែនជាអក្សរទេ។
            • ការកក់របស់អ្នក៖ សេវា កាលបរិច្ឆេទ អាសយដ្ឋានការងារ និងទីតាំងលើផែនទីបើអ្នកបានកំណត់ អ្វីដែលអ្នកសរសេរអំពីបញ្ហា តម្លៃ និងសារ និងរូបថតដែលអ្នកផ្ញើក្នុងការជជែក។
            • ការបង់ប្រាក់៖ ចំនួនទឹកប្រាក់ ស្ថានភាព និងលេខយោង។ ព័ត៌មានកាត ឬធនាគារ ត្រូវបានគ្រប់គ្រងដោយសេវាបង់ប្រាក់ (KHQR តាមធនាគាររបស់អ្នក)។ CamCare មិនឃើញលេខកាតរបស់អ្នកទេ។
            • ប្រាក់សងវិញ៖ នៅពេលយើងត្រូវសងប្រាក់អ្នក គណនីធនាគារ ឬកាបូបដែលអ្នកប្រាប់យើងឲ្យផ្ញើទៅ (រក្សាទុកជាកូដសម្ងាត់ សម្រាប់ប្រាក់សងវិញលើកក្រោយផងដែរ)។
            • សម្រាប់អ្នកផ្តល់សេវា៖ ព័ត៌មានអាជីវកម្ម អត្តសញ្ញាណប័ណ្ណ និងវិញ្ញាបនបត្រ ឬការបញ្ជាក់ដែលអ្នកផ្ញើដើម្បីផ្ទៀងផ្ទាត់ រូបថតរបស់អ្នក ទីតាំងមូលដ្ឋានដែលអ្នកធ្វើការ (ប្រហែល ១០០ ម៉ែត្រ) និងចម្ងាយដែលអ្នកធ្វើដំណើរ និងគណនីធនាគារ ឬកាបូបដែលយើងបង់ប្រាក់ឲ្យអ្នក (រក្សាទុកជាកូដសម្ងាត់)។
            • ការវាយតម្លៃ និងរបាយការណ៍ដែលអ្នកសរសេរ។
            • កំណត់ត្រាសុវត្ថិភាព៖ ពេលដែលអ្នកចូល និងពីបណ្តាញណា ដើម្បីការពារគណនីរបស់អ្នក។
            """),
        new("ហេតុអ្វីយើងប្រើវា", """
            • ដើម្បីឲ្យការកក់ដំណើរការ៖ ឲ្យអ្នកផ្តល់សេវាដឹងថាត្រូវទៅណា និងទាក់ទងអ្នកដោយរបៀបណា ហើយអ្នកដឹងថាអ្នកណានឹងមក។
            • ដើម្បីទទួលការបង់ប្រាក់ រក្សាវាឲ្យមានសុវត្ថិភាពរហូតដល់ការងាររួច បង់ប្រាក់ឲ្យអ្នកផ្តល់សេវា និងផ្ញើប្រាក់សងវិញ។
            • ដើម្បីពិនិត្យអ្នកផ្តល់សេវា មុនពេលពួកគេអាចទទួលការកក់។
            • ដើម្បីរក្សាសុវត្ថិភាព៖ ពិនិត្យរបាយការណ៍ និងបញ្ហា ហើយបញ្ឈប់ការប្រើប្រាស់ខុស។
            • ដើម្បីផ្ញើការជូនដំណឹងក្នុងកម្មវិធី និងតាម Telegram ប្រសិនបើអ្នកបើកវា។
            • ដើម្បីគោរពច្បាប់ ឧទាហរណ៍ រក្សាកំណត់ត្រាការបង់ប្រាក់។
            យើងមិនលក់ព័ត៌មានរបស់អ្នក ហើយមិនប្រើវាសម្រាប់ការផ្សាយពាណិជ្ជកម្មទេ។
            """),
        new("អ្នកណាឃើញអ្វី", """
            • អ្នកផ្តល់សេវាឃើញឈ្មោះ លេខទូរស័ព្ទ និងអាសយដ្ឋានការងាររបស់អ្នក តែសម្រាប់ការកក់ជាមួយពួកគេប៉ុណ្ណោះ ហើយអាសយដ្ឋានពិតប្រាកដ និងទីតាំងលើផែនទី បង្ហាញតែក្រោយពេលអ្នកបានបង់ប្រាក់។
            • អតិថិជនឃើញឈ្មោះអាជីវកម្ម រូបថត សេវា និងការវាយតម្លៃរបស់អ្នកផ្តល់សេវា និងចម្ងាយប្រហែល ប៉ុន្តែមិនឃើញទីតាំងមូលដ្ឋានទេ។
            • ការវាយតម្លៃបង្ហាញឈ្មោះខ្លី ដូចជា "Srey P."។
            • បុគ្គលិក CamCare ឃើញអ្វីដែលពួកគេត្រូវការសម្រាប់ជំនួយ សុវត្ថិភាព និងការបង់ប្រាក់។ សកម្មភាពសំខាន់ៗរបស់ពួកគេត្រូវបានកត់ត្រាទុក។
            • សេវាដែលដំណើរការ CamCare ឲ្យយើង៖ ម៉ាស៊ីនមេ កន្លែងផ្ទុករូបថត អ៊ីមែល និង Telegram សម្រាប់ការជូនដំណឹង។ ការជូនដំណឹងមិនដែលមានអាសយដ្ឋាន លេខទូរស័ព្ទ ឬសារជជែករបស់អ្នកទេ។
            """),
        new("រូបថត", "នៅពេលអ្នកផ្ញើរូបថតក្នុងការជជែក ឬអ្នកផ្តល់សេវាបន្ថែមរូបថតទៅទំព័ររបស់ពួកគេ CamCare លុបព័ត៌មានទីតាំងដែលលាក់ក្នុងរូបថតចេញ មុនពេលរក្សាទុក។"),
        new("យើងរក្សាទុករយៈពេលប៉ុន្មាន", "យើងរក្សាព័ត៌មានរបស់អ្នក ខណៈគណនីរបស់អ្នកនៅបើក។ នៅពេលអ្នកលុបគណនី យើងលុបឈ្មោះ អ៊ីមែល លេខទូរស័ព្ទ ពាក្យសម្ងាត់ អាសយដ្ឋានដែលបានរក្សាទុក ការជូនដំណឹង ការភ្ជាប់ Telegram និងសម្រាប់អ្នកផ្តល់សេវា រូបថត ឯកសារ តំបន់ធ្វើការ និងគណនីទទួលប្រាក់។ អាសយដ្ឋាន និងទីតាំងលើផែនទីក៏ត្រូវបានលុបចេញពីការកក់ពីមុនរបស់អ្នកដែរ។ យើងរក្សាការកក់ ការបង់ប្រាក់ និងការវាយតម្លៃ ដោយគ្មានឈ្មោះរបស់អ្នក ព្រោះច្បាប់ និងភាគីម្ខាងទៀតត្រូវការវា។ វានឹងបង្ហាញថា \"អ្នកប្រើដែលបានលុប\" ឬ \"អតិថិជនពីមុន\"។"),
        new("ជម្រើសរបស់អ្នក", """
            • ប្តូរឈ្មោះ លេខទូរស័ព្ទ និងភាសានៅក្នុងប្រវត្តិរូបរបស់អ្នក។
            • បើក ឬបិទការជូនដំណឹង Telegram នៅពេលណាក៏បាន។
            • លុបគណនីរបស់អ្នកក្នុងកម្មវិធី (ប្រវត្តិរូប) ឬនៅលើគេហទំព័រ (ការកំណត់)។
            • ស្នើសុំច្បាប់ចម្លងនៃព័ត៌មានដែលយើងមានអំពីអ្នកពីផ្នែកជំនួយរបស់យើង។
            """),
        new("សុវត្ថិភាព", "ពាក្យសម្ងាត់ត្រូវបាន hash វគ្គចូលផុតកំណត់ ហើយអាចបញ្ចប់បាន គណនីបុគ្គលិកត្រូវការជំហានចូលទីពីរ ហើយលេខគណនីទទួលប្រាក់ត្រូវបានធ្វើជាកូដសម្ងាត់។ គ្មានប្រព័ន្ធណាល្អឥតខ្ចោះទេ៖ ប្រសិនបើអ្នកគិតថាមាននរណាម្នាក់ប្រើគណនីរបស់អ្នក សូមប្តូរពាក្យសម្ងាត់ ហើយប្រាប់យើង។"),
        new("កុមារ", "CamCare សម្រាប់មនុស្សដែលមានអាយុ 18 ឆ្នាំឡើងទៅ។"),
        new("ការផ្លាស់ប្តូរ", "ប្រសិនបើយើងផ្លាស់ប្តូរគោលការណ៍នេះក្នុងរបៀបដែលសំខាន់ យើងនឹងប្រាប់អ្នកក្នុងកម្មវិធី មុនពេលវាចូលជាធរមាន។ កាលបរិច្ឆេទនៅខាងលើបង្ហាញកំណែចុងក្រោយ។"),
        new("ទំនាក់ទំនង", "សំណួរអំពីព័ត៌មានរបស់អ្នក សូមផ្ញើទៅផ្នែកជំនួយ CamCare។ អ្នកអាចរកឃើញគណនី Telegram និងអ៊ីមែលនៅក្រោម ជំនួយ។"),
    ]);

    private static readonly LegalDocument TermsEn = new("terms", "en", "Terms of use", Updated,
    [
        new("What CamCare is", "CamCare is a marketplace: it helps you find, book and pay a provider for a job at home. The providers are independent people and companies, not CamCare staff. They are responsible for their work; CamCare checks who they are, holds your payment safely and helps when something goes wrong. By using CamCare you agree to these terms."),
        new("Your account", """
            • You must be 18 or over and give your real name and phone number.
            • One account per person. Keep your password to yourself; you are responsible for what happens in your account.
            • Tell us at once if you think someone else is using it.
            """),
        new("Booking and price", "You send a request; the provider accepts it or, for jobs that need a look first, sends a quotation. The price you agree in the app is the price of the job. If the work changes, the provider sends a new quotation for you to accept or decline; you never pay for work you did not agree to."),
        new("Paying", """
            • Pay through CamCare (KHQR), never in cash or to the provider directly. CamCare holds the money until you confirm the job is done, or until the time to raise a problem has passed.
            • If you pay outside CamCare, we cannot protect your money or help if something goes wrong.
            • A provider who asks to be paid outside CamCare breaks these terms: please report it.
            """),
        new("Cancelling", """
            • Before paying, you can cancel at no cost.
            • After paying, you can cancel for free until 3 hours before the job starts.
            • Later than that, the provider keeps 20% for keeping the time for you, and the rest is refunded.
            • If the provider cancels or does not come, you get all your money back.
            • If the provider has not confirmed that they are coming 1 hour before the job, you can cancel and get all your money back.
            Refunds are sent by bank transfer to the account you give us in the booking.
            """),
        new("When something goes wrong", "Use \"Report a problem\" on the booking. Your payment stays held while we look. The provider can give their side, and a CamCare admin decides: a full refund, part of it, or payment to the provider. For behaviour, such as rudeness or a safety worry, use \"Report\"; if you are in danger, call 117 first."),
        new("For providers", """
            • You join for free after CamCare has checked your ID and your certificate or a client reference.
            • CamCare keeps a commission on labour (12% at launch; the current rate is shown to admins and in your earnings). Parts and materials in a quotation carry no commission.
            • Your earnings from a finished job are held for 7 days, the time the customer has to report a problem. After that they are paid on the next Monday to the account you set, with a transfer reference.
            • Before each job, tell the customer in the app that you are coming. If you cancel a paid job you get 1 mark; if you do not come you get 2. With 3 marks in 30 days, new customers cannot find you until CamCare has checked.
            • If a customer says that you did not come, answer within 2 hours. If you do not answer, the customer gets all their money back.
            • Arrive on time, do the work agreed, keep prices in the app and treat customers with respect. Repeated reports may lead to suspension.
            """),
        new("Reviews and reports", "Reviews must be honest and about a real job. We hide reviews with insults or personal details, or that are not about the job; we do not hide a review only because it is negative. Reports must be true; making false reports on purpose breaks these terms."),
        new("Behaviour", "Be respectful and safe. No harassment, threats, discrimination or misuse of anyone's information. CamCare can warn, suspend or close an account that breaks these terms, and will tell you why when it is safe to do so."),
        new("Responsibility", "CamCare is responsible for running the app, holding payments and handling problems fairly. The provider is responsible for the work. As far as the law allows, CamCare is not responsible for losses caused by the provider's work, but we will help you through the problem process and refund held payments where the decision says so."),
        new("Ending", "You can delete your account at any time once your bookings and payments are settled. Records that the law requires are kept, without your name."),
        new("Law and changes", "These terms follow the laws of the Kingdom of Cambodia. If we change them in a way that matters, we will tell you in the app before the change applies. Questions go to CamCare support, under Help."),
    ]);

    private static readonly LegalDocument TermsKm = new("terms", "km", "លក្ខខណ្ឌប្រើប្រាស់", Updated,
    [
        new("CamCare ជាអ្វី", "CamCare គឺជាទីផ្សារមួយ៖ វាជួយអ្នកស្វែងរក កក់ និងបង់ប្រាក់ឲ្យអ្នកផ្តល់សេវាសម្រាប់ការងារនៅផ្ទះ។ អ្នកផ្តល់សេវាគឺជាបុគ្គល និងក្រុមហ៊ុនឯករាជ្យ មិនមែនជាបុគ្គលិក CamCare ទេ។ ពួកគេទទួលខុសត្រូវចំពោះការងាររបស់ពួកគេ។ CamCare ពិនិត្យថាពួកគេជានរណា រក្សាការបង់ប្រាក់របស់អ្នកឲ្យមានសុវត្ថិភាព និងជួយនៅពេលមានបញ្ហា។ ដោយការប្រើ CamCare អ្នកយល់ព្រមនឹងលក្ខខណ្ឌទាំងនេះ។"),
        new("គណនីរបស់អ្នក", """
            • អ្នកត្រូវមានអាយុ 18 ឆ្នាំឡើងទៅ ហើយផ្តល់ឈ្មោះ និងលេខទូរស័ព្ទពិតរបស់អ្នក។
            • មនុស្សម្នាក់ គណនីមួយ។ រក្សាពាក្យសម្ងាត់សម្រាប់ខ្លួនឯង។ អ្នកទទួលខុសត្រូវចំពោះអ្វីដែលកើតឡើងក្នុងគណនីរបស់អ្នក។
            • ប្រាប់យើងភ្លាមៗ ប្រសិនបើអ្នកគិតថាមាននរណាម្នាក់កំពុងប្រើវា។
            """),
        new("ការកក់ និងតម្លៃ", "អ្នកផ្ញើសំណើ អ្នកផ្តល់សេវាទទួលយក ឬសម្រាប់ការងារដែលត្រូវមើលជាមុន ផ្ញើសម្រង់តម្លៃ។ តម្លៃដែលអ្នកយល់ព្រមក្នុងកម្មវិធី គឺជាតម្លៃនៃការងារ។ ប្រសិនបើការងារផ្លាស់ប្តូរ អ្នកផ្តល់សេវាផ្ញើសម្រង់តម្លៃថ្មីឲ្យអ្នកទទួលយក ឬបដិសេធ។ អ្នកមិនដែលបង់ប្រាក់សម្រាប់ការងារដែលអ្នកមិនបានយល់ព្រមទេ។"),
        new("ការបង់ប្រាក់", """
            • បង់ប្រាក់តាម CamCare (KHQR) កុំបង់ជាសាច់ប្រាក់ ឬបង់ដោយផ្ទាល់ទៅអ្នកផ្តល់សេវា។ CamCare រក្សាប្រាក់រហូតដល់អ្នកបញ្ជាក់ថាការងាររួចរាល់ ឬរហូតដល់ពេលវេលាសម្រាប់រាយការណ៍បញ្ហាបានកន្លងផុត។
            • ប្រសិនបើអ្នកបង់ប្រាក់ក្រៅ CamCare យើងមិនអាចការពារប្រាក់របស់អ្នក ឬជួយបានទេ ប្រសិនបើមានបញ្ហា។
            • អ្នកផ្តល់សេវាដែលសុំឲ្យបង់ប្រាក់ក្រៅ CamCare បំពានលក្ខខណ្ឌទាំងនេះ៖ សូមរាយការណ៍។
            """),
        new("ការលុបចោល", """
            • មុនពេលបង់ប្រាក់ អ្នកអាចលុបចោលដោយមិនគិតថ្លៃ។
            • បន្ទាប់ពីបង់ប្រាក់ អ្នកអាចលុបចោលដោយឥតគិតថ្លៃ រហូតដល់ 3 ម៉ោងមុនការងារចាប់ផ្តើម។
            • ក្រោយពេលនោះ អ្នកផ្តល់សេវារក្សា 20% សម្រាប់ការទុកពេលវេលាឲ្យអ្នក ហើយប្រាក់ដែលនៅសល់ត្រូវបានសងវិញ។
            • ប្រសិនបើអ្នកផ្តល់សេវាលុបចោល ឬមិនមក អ្នកទទួលបានប្រាក់ទាំងអស់មកវិញ។
            • ប្រសិនបើនៅសល់ 1 ម៉ោងមុនការងារ ហើយអ្នកផ្តល់សេវាមិនទាន់បញ្ជាក់ថានឹងមក អ្នកអាចលុបចោល ហើយទទួលបានប្រាក់ទាំងអស់មកវិញ។
            ប្រាក់សងវិញត្រូវបានផ្ញើតាមការផ្ទេរប្រាក់ធនាគារ ទៅគណនីដែលអ្នកផ្តល់ឲ្យយើងក្នុងការកក់។
            """),
        new("នៅពេលមានបញ្ហា", "ប្រើ \"រាយការណ៍បញ្ហា\" នៅលើការកក់។ ការបង់ប្រាក់របស់អ្នកនៅតែត្រូវបានរក្សាទុក ខណៈយើងពិនិត្យ។ អ្នកផ្តល់សេវាអាចផ្តល់ការពន្យល់របស់ពួកគេ ហើយអ្នកគ្រប់គ្រង CamCare សម្រេច៖ សងប្រាក់ទាំងអស់ សងមួយផ្នែក ឬបង់ឲ្យអ្នកផ្តល់សេវា។ សម្រាប់អាកប្បកិរិយា ដូចជាការនិយាយមិនគួរសម ឬការព្រួយបារម្ភពីសុវត្ថិភាព សូមប្រើ \"រាយការណ៍\"។ ប្រសិនបើអ្នកមានគ្រោះថ្នាក់ សូមហៅលេខ 117 ជាមុនសិន។"),
        new("សម្រាប់អ្នកផ្តល់សេវា", """
            • អ្នកចូលរួមដោយឥតគិតថ្លៃ បន្ទាប់ពី CamCare បានពិនិត្យអត្តសញ្ញាណប័ណ្ណ និងវិញ្ញាបនបត្រ ឬការបញ្ជាក់ពីអតិថិជនរបស់អ្នក។
            • CamCare យកកម្រៃជើងសារលើកម្លាំងពលកម្ម (12% នៅពេលចាប់ផ្តើម អត្រាបច្ចុប្បន្នបង្ហាញក្នុងប្រាក់ចំណូលរបស់អ្នក)។ គ្រឿងបន្លាស់ និងសម្ភារៈក្នុងសម្រង់តម្លៃមិនមានកម្រៃជើងសារទេ។
            • ប្រាក់ចំណូលពីការងារដែលបានបញ្ចប់ត្រូវបានរក្សាទុក 7 ថ្ងៃ ដែលជារយៈពេលអតិថិជនអាចរាយការណ៍បញ្ហា។ បន្ទាប់មក វាត្រូវបានបង់នៅថ្ងៃច័ន្ទបន្ទាប់ ទៅគណនីដែលអ្នកកំណត់ ជាមួយលេខយោងនៃការផ្ទេរ។
            • មុនការងារនីមួយៗ សូមប្រាប់អតិថិជនក្នុងកម្មវិធីថាអ្នកនឹងមក។ បើអ្នកលុបចោលការងារដែលបានបង់ប្រាក់ អ្នកទទួលបាន 1 ពិន្ទុអវិជ្ជមាន។ បើអ្នកមិនមក អ្នកទទួលបាន 2។ បើមានពិន្ទុអវិជ្ជមាន 3 ក្នុង 30 ថ្ងៃ អតិថិជនថ្មីមិនអាចរកអ្នកឃើញទេ រហូតដល់ CamCare បានពិនិត្យ។
            • បើអតិថិជននិយាយថាអ្នកមិនបានមក សូមឆ្លើយក្នុង 2 ម៉ោង។ បើអ្នកមិនឆ្លើយ អតិថិជនទទួលបានប្រាក់ទាំងអស់មកវិញ។
            • មកទាន់ពេល ធ្វើការងារដែលបានព្រមព្រៀង រក្សាតម្លៃក្នុងកម្មវិធី និងគោរពអតិថិជន។ របាយការណ៍ច្រើនដងអាចនាំឲ្យមានការផ្អាក។
            """),
        new("ការវាយតម្លៃ និងរបាយការណ៍", "ការវាយតម្លៃត្រូវតែស្មោះត្រង់ និងអំពីការងារពិត។ យើងលាក់ការវាយតម្លៃដែលមានពាក្យប្រមាថ ឬព័ត៌មានផ្ទាល់ខ្លួន ឬមិនមែនអំពីការងារ។ យើងមិនលាក់ការវាយតម្លៃ ដោយគ្រាន់តែវាអវិជ្ជមាននោះទេ។ របាយការណ៍ត្រូវតែពិត។ ការធ្វើរបាយការណ៍មិនពិតដោយចេតនា បំពានលក្ខខណ្ឌទាំងនេះ។"),
        new("អាកប្បកិរិយា", "សូមគោរពគ្នា និងរក្សាសុវត្ថិភាព។ គ្មានការយាយី ការគំរាមកំហែង ការរើសអើង ឬការប្រើប្រាស់ព័ត៌មានរបស់អ្នកដទៃខុសឡើយ។ CamCare អាចព្រមាន ផ្អាក ឬបិទគណនីដែលបំពានលក្ខខណ្ឌទាំងនេះ ហើយនឹងប្រាប់អ្នកពីមូលហេតុ នៅពេលដែលមានសុវត្ថិភាព។"),
        new("ការទទួលខុសត្រូវ", "CamCare ទទួលខុសត្រូវចំពោះការដំណើរការកម្មវិធី ការរក្សាការបង់ប្រាក់ និងការដោះស្រាយបញ្ហាដោយយុត្តិធម៌។ អ្នកផ្តល់សេវាទទួលខុសត្រូវចំពោះការងារ។ តាមដែលច្បាប់អនុញ្ញាត CamCare មិនទទួលខុសត្រូវចំពោះការខូចខាតដែលបណ្តាលមកពីការងាររបស់អ្នកផ្តល់សេវាទេ ប៉ុន្តែយើងនឹងជួយអ្នកតាមដំណើរការដោះស្រាយបញ្ហា និងសងប្រាក់ដែលបានរក្សាទុក តាមការសម្រេច។"),
        new("ការបញ្ចប់", "អ្នកអាចលុបគណនីរបស់អ្នកនៅពេលណាក៏បាន នៅពេលការកក់ និងការបង់ប្រាក់របស់អ្នកត្រូវបានដោះស្រាយរួច។ កំណត់ត្រាដែលច្បាប់តម្រូវ ត្រូវបានរក្សាទុក ដោយគ្មានឈ្មោះរបស់អ្នក។"),
        new("ច្បាប់ និងការផ្លាស់ប្តូរ", "លក្ខខណ្ឌទាំងនេះអនុវត្តតាមច្បាប់នៃព្រះរាជាណាចក្រកម្ពុជា។ ប្រសិនបើយើងផ្លាស់ប្តូរវាក្នុងរបៀបដែលសំខាន់ យើងនឹងប្រាប់អ្នកក្នុងកម្មវិធី មុនពេលការផ្លាស់ប្តូរចូលជាធរមាន។ សំណួរ សូមផ្ញើទៅផ្នែកជំនួយ CamCare នៅក្រោម ជំនួយ។"),
    ]);
}
