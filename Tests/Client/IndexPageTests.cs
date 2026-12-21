using Vault.Client;
using Vault.Client.Pages;

namespace Vault.Tests.Client;

/// <summary>
/// Tests of the home page of the client application, rendered without browser with bUnit.
/// </summary>
/// <remarks>
/// <see cref="LagoonTestContext{TApp}"/> runs the real <see cref="Main"/> class of the client project: the
/// translations come from the "Dico.xml" files of the application. The user is anonymous and every policy is
/// denied until the test calls "ContextProvider.SignIn" or "ContextProvider.GrantPolicies". The services
/// injected in the tested component are to register by the test ("Services.AddScoped...").
/// </remarks>
public class IndexPageTests : LagoonTestContext<Main>
{

    /// <summary>
    /// The home page renders for a connected user.
    /// </summary>
    [Fact]
    public void Index_RendersForAConnectedUser()
    {
        ContextProvider.SignIn();

        Action render = () => Render<Vault.Client.Pages.Index>();

        render.Should().NotThrow();
    }

    /// <summary>
    /// A Lagoon component shows the translated text and runs its event handler.
    /// </summary>
    [Fact]
    public void LgButton_ShowsTheTranslatedTextAndRunsTheClickHandler()
    {
        int clicks = 0;
        IRenderedComponent<LgButton> cut = Render<LgButton>(parameters => parameters
            .Add(button => button.Text, "#pageHomeTitle")
            .Add(button => button.OnClick, _ => clicks++));

        cut.Find("button").Click();

        cut.Find("button").TextContent.Should().Contain("pageHomeTitle".Translate());
        clicks.Should().Be(1);
    }

}
