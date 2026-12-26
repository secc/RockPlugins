// <copyright>
// Copyright Southeast Christian Church
//
// Licensed under the  Southeast Christian Church License (the "License");
// you may not use this file except in compliance with the License.
// A copy of the License should be included with this file.
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using org.secc.RegistrationCart.ViewModels;
using Rock;
using Rock.Attribute;
using Rock.Blocks;

namespace org.secc.RegistrationCart.Blocks
{
    [DisplayName( "Registration Cart" )]
    [Category( "Registration Cart" )]
    [Description( "Shows the current person's cart with pricing and each registration's discount code." )]
    [IconCssClass( "fa fa-shopping-cart" )]
    [SupportedSiteTypes( Rock.Model.SiteType.Web )]

    [LinkedPage( "Checkout Page", Key = NavAttributeKey.CheckoutPage, IsRequired = false, Order = 0 )]
    [LinkedPage( "Catalog Page", Key = NavAttributeKey.CatalogPage, IsRequired = false, Order = 1 )]
    [LinkedPage( "Offering Detail Page", Key = NavAttributeKey.OfferingDetailPage, IsRequired = false, Order = 2,
        Description = "Where a line's Edit link goes (the offering page in edit mode)." )]
    [BooleanField( "Show Family Members", Key = AttributeKey.ShowFamilyMembers, DefaultBooleanValue = true, Order = 3,
        Description = "Under the cart's lines, list the family: who is in the cart or registered, and for each child who isn't yet, a link to the camp they can be registered for. Needs the Catalog Page and Offering Detail Page." )]

    [Rock.SystemGuid.EntityTypeGuid( SystemGuid.EntityType.BLOCK_CART )]
    [Rock.SystemGuid.BlockTypeGuid( SystemGuid.BlockType.CART )]
    public class Cart : RegistrationCartBlockBase
    {
        private static class AttributeKey
        {
            public const string ShowFamilyMembers = "ShowFamilyMembers";
        }

        public override string ObsidianFileUrl => ObsidianBlockUrl( "cart" );

        protected override string LineEditUrl( Model.CartLineItem line ) => OfferingPageEditUrl( line );

        public override object GetObsidianBlockInitialization()
        {
            var manager = GetCartManager();
            var cart = manager?.GetOpenCart();
            return new CartInitializationBox
            {
                Navigation = BuildNavigation( cart ),
                Cart = ToBag( manager?.Price( cart ) ?? global::org.secc.RegistrationCart.Domain.Pricing.PricedCart.Empty, cart, Problems( cart ) ),
                Family = Family( manager, cart )
            };
        }

        /// <summary>
        /// Once something is in the cart: who in the family is going, who isn't yet, and a link
        /// for each of those to the camp they can be registered for.
        /// </summary>
        private List<FamilyMemberBag> Family( Services.CartManager manager, Model.Cart cart )
        {
            if ( manager == null || cart?.LineItems.Any() != true || !GetAttributeValue( AttributeKey.ShowFamilyMembers ).AsBoolean( true ) )
            {
                return new List<FamilyMemberBag>();
            }

            return new Services.FamilyOverview( RockContext ).Build( manager, GetCurrentPerson(), cart,
                ( offeringKey, personAliasId, instanceId ) => this.GetLinkedPageUrl( NavAttributeKey.OfferingDetailPage, new Dictionary<string, string>
                {
                    [OfferingKeyParameter] = offeringKey,
                    [PersonParameter] = personAliasId.ToString(),
                    [OptionParameter] = instanceId.ToString()
                } ),
                ( campKey, personAliasId, campusId ) =>
                {
                    var parameters = new Dictionary<string, string> { [CampParameter] = campKey, [PersonParameter] = personAliasId.ToString() };
                    if ( campusId.HasValue )
                    {
                        parameters[CampusParameter] = campusId.Value.ToString();
                    }

                    return this.GetLinkedPageUrl( NavAttributeKey.CatalogPage, parameters );
                } );
        }

        /// <summary>What checkout would refuse, shown on the lines now so they can be fixed first.</summary>
        private List<Services.CheckoutProblem> Problems( Model.Cart cart ) =>
            cart?.LineItems.Any() == true ? new Services.CheckoutProcessor( RockContext ).Validate( cart ) : new List<Services.CheckoutProblem>();

        [BlockAction]
        public BlockActionResult RemoveLineItem( int lineItemId )
        {
            var manager = GetCartManager();
            if ( manager == null )
            {
                return ActionUnauthorized( "Please sign in." );
            }

            // Refused (the cart is being checked out): say so and send no cart, so the page keeps
            // showing the lines that are being paid for instead of an empty cart.
            var refused = manager.RemoveLineItem( lineItemId );
            return refused != null
                ? ActionOk( new CartResultBag { ErrorMessage = refused } )
                : CartResult( manager, null );
        }

        private BlockActionResult CartResult( Services.CartManager manager, string error )
        {
            var cart = manager.GetOpenCart();
            return ActionOk( new CartResultBag
            {
                ErrorMessage = error,
                Cart = ToBag( manager.Price( cart ), cart, Problems( cart ) ),
                Family = Family( manager, cart )
            } );
        }
    }
}
