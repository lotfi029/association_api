using System.Linq.Expressions;

namespace Notifications.Domain;

/// <summary>One browser on one computer or phone, or the app on an iPhone's home screen (association_docs#306). It has one owner at a time:
/// the last employee whose page started there. What an earlier owner chose is kept.</summary>
internal sealed class Device
{
    private readonly List<DeviceEmployee> _employees = [];

    private Device()
    {
    }

    public Device(Guid number, PushAddress address)
    {
        Id = Guid.CreateVersion7();
        IsNow(number, address);
    }

    public Guid Id { get; private init; }

    /// <summary>A random number the browser keeps. It says nothing about the person.</summary>
    public Guid Number { get; private set; }

    /// <summary>Where the push server of the browser's maker takes a push for it. Never written to the log. Null once that server said that
    /// it is gone (association_docs#311), or the browser has another number now: nothing goes there until a page starts there again, with the
    /// address it has then. What each person chose there is kept, so that nobody turns it on twice.</summary>
    public string? Endpoint { get; private set; }

    /// <summary>The device's public key, and the secret it shares with us: a push is sealed with both, so only the device reads it.</summary>
    public string P256dh { get; private set; } = null!;

    public string Auth { get; private set; } = null!;

    public PushAddress? Address => Endpoint is null ? null : new PushAddress(Endpoint, P256dh, Auth);

    public IReadOnlyCollection<DeviceEmployee> Employees => _employees;

    /// <summary>A browser renews its address now and then, and one whose storage was cleared has a new number.</summary>
    public void IsNow(Guid number, PushAddress address) => (Number, Endpoint, P256dh, Auth) = (number, address.Endpoint, address.P256dh, address.Auth);

    /// <summary>The browser was known by another number before: who chose something there, and nothing here yet, finds it here as it was.</summary>
    public void GoesOnFrom(Device before) =>
        _employees.AddRange(before._employees.Where(e => !_employees.Exists(mine => mine.EmployeeId == e.EmployeeId)).Select(e => e.On(Id)));

    /// <summary>The person's page started there: the device is theirs, and nobody else's.</summary>
    public DeviceEmployee TakenBy(Guid employeeId, DateTimeOffset atUtc)
    {
        DeviceEmployee? mine = _employees.Find(e => e.EmployeeId == employeeId);
        if (mine is null)
        {
            mine = new DeviceEmployee(Id, employeeId);
            _employees.Add(mine);
        }

        foreach (DeviceEmployee other in _employees)
        {
            other.Owns(other == mine);
        }

        mine.SignedIn(atUtc);
        return mine;
    }
}

/// <summary>What a browser gives to be reached at.</summary>
internal sealed record PushAddress(string Endpoint, string P256dh, string Auth);

/// <summary>What one employee chose on one device.</summary>
internal sealed class DeviceEmployee
{
    private DeviceEmployee()
    {
    }

    public DeviceEmployee(Guid deviceId, Guid employeeId)
    {
        DeviceId = deviceId;
        EmployeeId = employeeId;
    }

    public Guid DeviceId { get; private init; }
    public Guid EmployeeId { get; private init; }

    /// <summary>Without a sign-in for so long, the device gets nothing more: an old phone goes quiet.</summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromDays(30);

    /// <summary>Whether pushes go to this person on this device, as far as the device knows: it is theirs and on, they did not leave it by the
    /// button, and they signed in there lately. The database runs it as it is written here.</summary>
    public static Expression<Func<DeviceEmployee, bool>> GetsPushes(DateTimeOffset now)
    {
        DateTimeOffset quietBy = now - QuietAfter;
        return e => e.IsOwner && e.IsOn && !e.IsPaused && e.LastSignInAtUtc > quietBy;
    }

    /// <summary>The same choice on another device, which is not theirs until their page starts there.</summary>
    public DeviceEmployee On(Guid deviceId) => new(deviceId, EmployeeId) { IsOn = IsOn, IsPaused = IsPaused, LastSignInAtUtc = LastSignInAtUtc };

    /// <summary>They pressed «تفعيل». Off until then.</summary>
    public bool IsOn { get; private set; }

    /// <summary>They left by the sign-out button, and did not sign in there again. The idle sign-out and the end of a session pause nothing.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>The last time their page started there, signed in. A session lasts 10 hours at most, so it is as good as the sign-in itself.</summary>
    public DateTimeOffset LastSignInAtUtc { get; private set; }

    /// <summary>They are the last who signed in there: only they get pushes on it.</summary>
    public bool IsOwner { get; private set; }

    public void Owns(bool isOwner) => IsOwner = isOwner;

    public void SignedIn(DateTimeOffset atUtc) => (LastSignInAtUtc, IsPaused) = (atUtc, false);

    public void Pause() => IsPaused = true;

    /// <summary>True when that changed something.</summary>
    public bool Turn(bool isOn)
    {
        bool changed = IsOn != isOn;
        IsOn = isOn;
        return changed;
    }
}
