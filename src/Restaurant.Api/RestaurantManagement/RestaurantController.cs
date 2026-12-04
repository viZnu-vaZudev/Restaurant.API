using Microsoft.AspNetCore.Mvc;
using Restaurant.Api.Saas;

namespace Restaurant.Api.RestaurantManagement;

[ApiController]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true)]
[TypeFilter(typeof(SaasExceptionFilter))]
[RequestSizeLimit(32768)]
public abstract class RestaurantController : ControllerBase;
