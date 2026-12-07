// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Scripting.Tests
{
    public class ProcessTests : IClassFixture<Fixture>
    {
        private readonly ITestOutputHelper _output;

        public ProcessTests(Fixture fixture, ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void Process_ReplacesVariableSubstitution_ReturnsCorrectResult()
        {
            var variables = new Dictionary<string, object?>
            {
                ["name"] = "Alice",
                ["age"] = 30
            };

            string input = "Hello, @name! You are @age years old.";
            string expected = "Hello, Alice! You are 30 years old.";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Fail($"Evaluation failed: {err.Message}"));
            result.OnSuccess(value => Assert.Equal(expected, value));
        }

        [Fact]
        public void Process_EvaluatesExpression_ReturnsCorrectResult()
        {
            var variables = new Dictionary<string, object?>
            {
                ["a"] = 5,
                ["b"] = 10
            };

            string input = "Sum: @(a + b), product: @(a * b)";
            string expected = "Sum: 15, product: 50";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Fail($"Evaluation failed: {err.Message}"));
            result.OnSuccess(value => Assert.Equal(expected, value));
        }

        [Fact]
        public void Process_MixedVariableAndExpressionSubstitution_ReturnsCorrectResult()
        {
            var variables = new Dictionary<string, object?>
            {
                ["x"] = 2,
                ["y"] = 3
            };

            string input = "Variables: @x and @y, sum: @(x + y)";
            string expected = "Variables: 2 and 3, sum: 5";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Fail($"Evaluation failed: {err.Message}"));
            result.OnSuccess(value => Assert.Equal(expected, value));
        }

        [Fact]
        public void Process_HandlesNestedExpressionInAtParentheses_ReturnsCorrectResult()
        {
            var variables = new Dictionary<string, object?> { ["val"] = 4 };
            string input = "Square plus one: @((val * val) + 1)";
            string expected = "Square plus one: 17";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Fail($"Evaluation failed: {err.Message}"));
            result.OnSuccess(value => Assert.Equal(expected, value));
        }

        [Fact]
        public void Process_EscapesAtSymbols_ReturnsCorrectResult()
        {
            var variables = new Dictionary<string, object?> { ["test"] = "value" };
            string input = "This is @@escaped and \\@also escaped, real: @test";
            string expected = "This is @escaped and @also escaped, real: value";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Fail($"Evaluation failed: {err.Message}"));
            result.OnSuccess(value => Assert.Equal(expected, value));
        }

        [Fact]
        public void Process_UnknownVariable_ReturnsError()
        {
            var variables = new Dictionary<string, object?>();
            string input = "Unknown variable: @unknown";
            string expected = "KeyNotFound";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Contains(expected, err.Code));
            result.OnSuccess(value => Assert.Fail($"Evaluation succeeded"));
        }

        [Fact]
        public void Process_InvalidExpression_ReturnsError()
        {
            var variables = new Dictionary<string, object?>();
            string input = "Invalid expression: @(1 + )";
            string expected = "ScriptSyntax";

            var result = Eval.Process<string>(input, variables);

            result.OnFailure(err => Assert.Contains(expected, err.Code));
            result.OnSuccess(value => Assert.Fail($"Evaluation succeeded"));
        }

        [Theory]
        [InlineData("Secret: @test", "Secret: @secret", "@secret")]
        [InlineData("Secret: @test", "Secret: @(secret)", "@(secret)")]
        public void Process_VariableExpressionInjection_ReturnsShieldedString(string expr, string expected, string inj)
        {
            var variables = new Dictionary<string, object?>
            {
                ["secret"] = "qwerty",
                ["test"] = inj,
            };

            var result = Eval.Process<string>(expr, variables);

            result.OnFailure(err => Assert.Fail($"Evaluation failed: {err.Message}"));
            result.OnSuccess(value => Assert.Equal(expected, value));
        }
    }
}
