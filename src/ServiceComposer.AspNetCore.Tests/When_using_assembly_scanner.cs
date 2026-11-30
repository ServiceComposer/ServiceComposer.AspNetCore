using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore.Testing;
using TestClassLibraryWithHandlers;
using Xunit;
using IConfiguration = Microsoft.Extensions.Configuration.IConfiguration;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_using_assembly_scanner : DisposesWebApplicationFactories
    {
        [Fact]
        public async Task Matching_handlers_are_found()
        {
            // Arrange
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            // Act
            var response = await client.GetAsync("/empty-response/1");

            // Assert
            Assert.True(response.IsSuccessStatusCode);
        }

        static bool _invokedCustomizations = false;

        class EmptyCustomizations : IViewModelCompositionOptionsCustomization
        {
            public void Customize(ViewModelCompositionOptions options)
            {
                _invokedCustomizations = true;
            }
        }


        static IConfiguration? _customizationsThatAccessTheConfigurationConfig;

        class CustomizationsThatAccessTheConfiguration : IViewModelCompositionOptionsCustomization
        {
            public void Customize(ViewModelCompositionOptions options)
            {
                _customizationsThatAccessTheConfigurationConfig = options.Configuration;
            }
        }

        [Fact]
        public async Task Options_customization_are_invoked()
        {
            // Arrange
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            // Act
            var response = await client.GetAsync("/empty-response/1");

            // Assert
            Assert.True(response.IsSuccessStatusCode);
            Assert.True(_invokedCustomizations);
        }

        [Fact]
        public void Options_customization_throws_if_configuration_is_not_available()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                _ = DisposeAfterTest(new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
                (
                    configureServices: services =>
                    {
                        services.AddViewModelComposition(options =>
                        {
                            options.TypesFilter = type =>
                            {
                                if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                                {
                                    return true;
                                }

                                if (type == typeof(EmptyCustomizations))
                                {
                                    return false;
                                }

                                if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                                {
                                    return true;
                                }

                                return false;
                            };
                        });
                        services.AddRouting();
                        // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                    },
                    configure: app =>
                    {
                        app.UseRouting();
                        app.UseEndpoints(builder => builder.MapCompositionHandlers());
                    }
                )).CreateClient();
            });
        }

        [Fact]
        public void Options_customization_can_access_configuration_if_set()
        {
            // Arrange
            var config = new FakeConfig();
            using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(EmptyCustomizations))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    }, config);
                    services.AddRouting();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );

            // Act
            var client = factory.CreateClient();

            // Assert
            Assert.Same(config, _customizationsThatAccessTheConfigurationConfig);
        }

        [Fact]
        public void ViewModel_preview_handlers_are_registered_automatically()
        {
            IEnumerable<IViewModelPreviewHandler>? expectedPreviewHandlers = null;

            // Arrange
            using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());

                    expectedPreviewHandlers = app.ApplicationServices.GetServices<IViewModelPreviewHandler>();
                }
            );
            var client = factory.CreateClient();

            // Assert
            Assert.NotNull(expectedPreviewHandlers);
            Assert.True(expectedPreviewHandlers.Single().GetType() == typeof(TestPreviewHandler));
        }

        class TestEndpointScopedViewModelFactory : IEndpointScopedViewModelFactory
        {
            [HttpGet("/use-endpoint-scoped-factory/{id}")]
            public object CreateViewModel(HttpContext httpContext, ICompositionContext compositionContext)
            {
                return new TestModel();
            }
        }

        [Fact]
        public void Endpoint_scoped_factories_are_registered_automatically()
        {
            // Arrange
            TestEndpointScopedViewModelFactory? expectedInstance = null;

            using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());

                    expectedInstance = app.ApplicationServices.GetService<TestEndpointScopedViewModelFactory>();
                }
            );
            var client = factory.CreateClient();

            // Assert
            Assert.NotNull(expectedInstance);
        }

        [Fact]
        public async Task Endpoint_scoped_factories_is_used()
        {
            // Arrange
            var expectedValue = 1;
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.ResponseSerialization.DefaultResponseCasing = ResponseCasing.PascalCase;
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            // Act
            var response = await client.GetAsync($"/use-endpoint-scoped-factory/{expectedValue}");

            var responseString = await response.Content.ReadAsStringAsync();
            var responseObj = JsonSerializer.Deserialize<TestModel>(responseString)!;

            // Assert
            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal(expectedValue, responseObj.Value);
        }

        [Fact]
        public async Task GenericEventHandlers_are_registered_and_used()
        {
            // Arrange
            var expectedValue = 1;
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.ResponseSerialization.DefaultResponseCasing = ResponseCasing.PascalCase;
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    services.AddControllers();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            // Act
            var response = await client.GetAsync($"/raise-event/{expectedValue}");

            var responseString = await response.Content.ReadAsStringAsync();
            var responseObj = JsonSerializer.Deserialize<TestModelWithEvent>(responseString)!;

            // Assert
            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal(expectedValue, responseObj.Id);
            Assert.Equal(expectedValue, responseObj.TheIdFromTheEvent);
        }
        
        [Fact]
        public async Task ContractLessCompositionHandlers_are_registered_and_used()
        {
            // Arrange
            var expectedValue = 1;
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_using_assembly_scanner>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.ResponseSerialization.DefaultResponseCasing = ResponseCasing.PascalCase;
                        options.TypesFilter = type =>
                        {
                            if (type.Assembly.FullName!.Contains("TestClassLibraryWithHandlers"))
                            {
                                return true;
                            }

                            if (type == typeof(CustomizationsThatAccessTheConfiguration))
                            {
                                return false;
                            }

                            if (type.IsNestedTypeOf<When_using_assembly_scanner>())
                            {
                                return true;
                            }

                            return false;
                        };
                    });
                    services.AddRouting();
                    services.AddControllers();
                    // TestContractLessCompositionHandler (in TestClassLibraryWithHandlers) uses IHttpContextAccessor via
                    // constructor injection. Host.CreateDefaultBuilder (used by the testing library) enables ValidateOnBuild
                    // in Development, which catches unresolvable dependencies at startup even when not exercised by the test.
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            // Act
            var response = await client.GetAsync($"/contract-less-handler/{expectedValue}");

            var responseString = await response.Content.ReadAsStringAsync();
            var responseObj = JsonSerializer.Deserialize<TestModel>(responseString)!;

            // Assert
            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal(expectedValue, responseObj.Value);
        }
    }
}