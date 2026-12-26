using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Domain.Tests;

/// <summary>association_docs#175: the e-mail of a person who can sign in, and the statuses that can follow another.</summary>
public sealed class EmployeeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void The_email_of_a_person_who_can_sign_in_is_never_emptied(string? email)
    {
        Employee employee = New("a@local");
        employee.GrantAccess(Now);

        Result result = Save(employee, email, "اسم جديد");

        Assert.Equal(EmployeeErrors.EmailNeededForSignIn.Code, result.Error.Code);
        Assert.Equal("a@local", employee.Email);
        Assert.Equal("الاسم", employee.FirstNameAr); // a refusal changes nothing
    }

    [Fact]
    public void It_may_be_replaced()
    {
        Employee employee = New("a@local");
        employee.GrantAccess(Now);

        Assert.True(Save(employee, "b@local").IsSuccess);
        Assert.Equal("b@local", employee.Email);
    }

    [Fact]
    public void Anyone_else_may_be_left_without_one()
    {
        Employee never = New("a@local");
        Assert.True(Save(never, null).IsSuccess);
        Assert.Null(never.Email);

        Employee had = New("a@local");
        had.GrantAccess(Now);
        had.ChangeStatus(EmploymentStatus.Suspended, Now); // turns the sign-in off
        Assert.True(Save(had, null).IsSuccess);
    }

    [Fact]
    public void A_person_who_signs_in_without_one_can_still_be_edited()
    {
        Employee employee = New(null);
        employee.GrantAccess(Now);

        Assert.True(Save(employee, null, "اسم جديد").IsSuccess);
        Assert.Equal("اسم جديد", employee.FirstNameAr);
    }

    /// <summary>The web offers exactly these (<c>NEXT_STATUSES</c> in <c>employee.model.ts</c>): change both together.</summary>
    [Theory]
    [InlineData("Active", "Inactive,Suspended,Terminated")]
    [InlineData("Inactive", "Active,Terminated")]
    [InlineData("Suspended", "Active,Terminated")]
    [InlineData("Terminated", "")]
    public void The_statuses_that_can_follow(string status, string expected)
    {
        EmploymentStatus from = Enum.Parse<EmploymentStatus>(status);
        IEnumerable<EmploymentStatus> next = Enum.GetValues<EmploymentStatus>().Where(to => to != from && At(from).ChangeStatus(to, Now, new DateOnly(2026, 12, 26)).IsSuccess);

        Assert.Equal(expected, string.Join(',', next));
    }

    private static Employee At(EmploymentStatus status)
    {
        Employee employee = New("a@local");
        employee.ChangeStatus(status, Now, new DateOnly(2026, 12, 26));
        return employee;
    }

    private static Employee New(string? email) => Employee.Create(
        employeeNumber: "EMP_0001", firstNameAr: "الاسم", lastNameAr: "العائلة", nationalId: "29001010100011", departmentId: Guid.CreateVersion7(),
        hireDate: new DateOnly(2026, 1, 1), notes: null, email: email, phoneNumber: null, dateOfBirth: null, address: null).Value!;

    private static Result Save(Employee employee, string? email, string firstNameAr = "الاسم") => employee.Update(
        firstNameAr, employee.LastNameAr, employee.DepartmentId, employee.HireDate, notes: null, email, phoneNumber: null, dateOfBirth: null, address: null, regenerateUserName: false);
}
