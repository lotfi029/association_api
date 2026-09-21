using BuildingBlocks.Messaging;
using FluentValidation;
using FluentValidation.Results;
using SharedKernel;

namespace BuildingBlocks.Behaviors;

internal sealed class ValidationDecorator
{
    internal sealed class CommandHandler<TCommand, TResponse>(
        ICommandHandler<TCommand, TResponse> innerHandler,
        IEnumerable<IValidator<TCommand>> Validators)
        : ICommandHandler<TCommand, TResponse>
        where TCommand : ICommand<TResponse>
    {
        public async Task<Result<TResponse>> HandleAsync(TCommand command, CancellationToken ct = default)
        {
            ValidationFailure[] validationFailures = await ValidateAsync(command, Validators);
            if (validationFailures.Length == 0)
            {
                return await innerHandler.HandleAsync(command, ct);
            }

            return CreateValidationError(validationFailures);
        }
    }
    internal sealed class CommandHandler<TCommand>(
        ICommandHandler<TCommand> innerHandler,
        IEnumerable<IValidator<TCommand>> Validators)
        : ICommandHandler<TCommand>
        where TCommand : ICommand
    {
        public async Task<Result> HandleAsync(TCommand command, CancellationToken ct = default)
        {
            ValidationFailure[] validationFailures = await ValidateAsync(command, Validators);
            if (validationFailures.Length == 0)
            {
                return await innerHandler.HandleAsync(command, ct);
            }

            return CreateValidationError(validationFailures);
        }
    }

    /// <summary>FIX-7: the query-side counterpart to <see cref="CommandHandler{TCommand,TResponse}"/> -
    /// until this session, <c>ModuleCqrsRegistration.DecorateQueryHandler</c> wrapped a query
    /// handler in <c>LoggingDecorator.QueryHandler</c> only, so every <c>AbstractValidator&lt;TQuery&gt;</c>
    /// in the module (seven existed before this session; <c>GetLeavesValidator</c> is the eighth)
    /// was registered in DI by Scrutor's scan but never once invoked - dead code that looked live.
    /// Same shape as the command decorator: short-circuits to a <see cref="ValidationError"/> on
    /// failure, otherwise calls through unchanged.</summary>
    internal sealed class QueryHandler<TQuery, TResponse>(
        IQueryHandler<TQuery, TResponse> innerHandler,
        IEnumerable<IValidator<TQuery>> Validators)
        : IQueryHandler<TQuery, TResponse>
        where TQuery : IQuery<TResponse>
    {
        public async Task<Result<TResponse>> HandleAsync(TQuery query, CancellationToken ct = default)
        {
            ValidationFailure[] validationFailures = await ValidateAsync(query, Validators);
            if (validationFailures.Length == 0)
            {
                return await innerHandler.HandleAsync(query, ct);
            }

            return CreateValidationError(validationFailures);
        }
    }

    private static async Task<ValidationFailure[]> ValidateAsync<TCommand>(
        TCommand command,
        IEnumerable<IValidator> validators)
    {
        if (!validators.Any())
        {
            return [];
        }

        var context = new ValidationContext<TCommand>(command);

        ValidationResult[] validationResult = await Task.WhenAll(
            validators.Select(validator => validator.ValidateAsync(context)));

        ValidationFailure[] validationFailures = [.. validationResult
            .Where(x => !x.IsValid)
            .SelectMany(x => x.Errors)];

        return validationFailures;
    }
    private static ValidationError CreateValidationError(ValidationFailure[] validationFailures) =>
        new([.. validationFailures.Select(f => Error.BadRequest(f.PropertyName, f.ErrorMessage))]);
}
